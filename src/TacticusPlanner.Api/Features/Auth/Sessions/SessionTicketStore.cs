using System.Buffers.Text;
using System.Data.Common;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Domain.SignInSessions;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Auth.Sessions;

/// <summary>
/// Keeps sessions in the planner database (<c>sign-in-sessions</c>), so the cookie holds only a random key and a
/// session can be ended from the server. The database sees the key's hash, never the key.
/// </summary>
public sealed partial class SessionTicketStore(
    IServiceScopeFactory scopeFactory,
    TimeProvider time,
    ILogger<SessionTicketStore> logger
) : ITicketStore
{
    private const int KeySize = 32;

    public async Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        var key = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(KeySize));
        var (issuer, subject) = OwnerOf(ticket);
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlannerDbContext>();

        db.SignInSessions.Add(new SignInSession
        {
            KeyHash = SignInSession.HashKey(key),
            Issuer = issuer,
            Subject = subject,
            Ticket = Serialize(ticket),
            ExpiresAt = ExpiryOf(ticket),
        });
        await db.SaveChangesAsync();

        // Sessions nobody came back to: a sign-in is rare enough, and often enough, to clear them here.
        var now = time.GetUtcNow();
        try
        {
            await db.SignInSessions.Where(session => session.ExpiresAt < now).ExecuteDeleteAsync();
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            // The new session is saved; the next sign-in clears the others.
            CleanUpFailed(logger, exception);
        }

        return key;
    }

    /// <summary>The daily renewal; a sign-in always starts a new session (<see cref="SessionCookieManager"/>). A session
    /// deleted meanwhile (sign-out, purge, another sign-in) stays deleted.</summary>
    public async Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        var hash = SignInSession.HashKey(key);
        var serialized = Serialize(ticket);
        var expiresAt = ExpiryOf(ticket);
        var now = time.GetUtcNow();
        await using var scope = scopeFactory.CreateAsyncScope();
        try
        {
            await scope.ServiceProvider.GetRequiredService<PlannerDbContext>().SignInSessions
                .Where(session => session.KeyHash == hash)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(session => session.Ticket, serialized)
                    .SetProperty(session => session.ExpiresAt, expiresAt)
                    .SetProperty(session => session.UpdatedAt, now));
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            // The endpoint has done its work by now, and throwing would report it as failed. The session is still
            // valid, and the next request renews it.
            RenewalFailed(logger, exception);
        }
    }

    public async Task<AuthenticationTicket?> RetrieveAsync(string key)
    {
        var hash = SignInSession.HashKey(key);
        await using var scope = scopeFactory.CreateAsyncScope();
        var stored = await scope.ServiceProvider.GetRequiredService<PlannerDbContext>().SignInSessions
            .Where(session => session.KeyHash == hash)
            .Select(session => session.Ticket)
            .FirstOrDefaultAsync();

        return stored is null ? null : TicketSerializer.Default.Deserialize(Convert.FromBase64String(stored));
    }

    public async Task RemoveAsync(string key)
    {
        var hash = SignInSession.HashKey(key);
        await using var scope = scopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<PlannerDbContext>().SignInSessions
            .Where(session => session.KeyHash == hash)
            .ExecuteDeleteAsync();
    }

    /// <summary>What Npgsql and EF Core throw when the database can't be reached or refuses a command. EF Core reports a
    /// transient failure as an <see cref="InvalidOperationException"/>.</summary>
    internal static bool IsDatabaseFailure(Exception exception) =>
        exception is DbException or DbUpdateException or InvalidOperationException or TimeoutException;

    private static string Serialize(AuthenticationTicket ticket) =>
        Convert.ToBase64String(TicketSerializer.Default.Serialize(ticket));

    private static (string Issuer, string Subject) OwnerOf(AuthenticationTicket ticket) =>
        (ticket.Principal.FindFirstValue("iss") ?? throw new InvalidOperationException("A session needs an issuer."),
            ticket.Principal.FindFirstValue("sub") ?? throw new InvalidOperationException("A session needs a subject."));

    private static DateTimeOffset ExpiryOf(AuthenticationTicket ticket) =>
        ticket.Properties.ExpiresUtc ?? throw new InvalidOperationException("A session needs an expiry.");

    [LoggerMessage(EventId = 4103, Level = LogLevel.Warning, Message = "Ended sign-in sessions could not be deleted.")]
    private static partial void CleanUpFailed(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 4104, Level = LogLevel.Warning, Message = "A sign-in session could not be renewed.")]
    private static partial void RenewalFailed(ILogger logger, Exception exception);
}
