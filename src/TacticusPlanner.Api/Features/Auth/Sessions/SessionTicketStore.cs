using System.Buffers.Text;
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
public sealed class SessionTicketStore(IServiceScopeFactory scopeFactory, TimeProvider time) : ITicketStore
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
        await db.SignInSessions.Where(session => session.ExpiresAt < now).ExecuteDeleteAsync();

        return key;
    }

    /// <summary>Also runs when someone signs in over a live session, possibly as another player, so the owner is
    /// written too. A session deleted meanwhile (sign-out, purge) stays deleted.</summary>
    public async Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        var hash = SignInSession.HashKey(key);
        var (issuer, subject) = OwnerOf(ticket);
        var serialized = Serialize(ticket);
        var expiresAt = ExpiryOf(ticket);
        var now = time.GetUtcNow();
        await using var scope = scopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<PlannerDbContext>().SignInSessions
            .Where(session => session.KeyHash == hash)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(session => session.Issuer, issuer)
                .SetProperty(session => session.Subject, subject)
                .SetProperty(session => session.Ticket, serialized)
                .SetProperty(session => session.ExpiresAt, expiresAt)
                .SetProperty(session => session.UpdatedAt, now));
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

    private static string Serialize(AuthenticationTicket ticket) =>
        Convert.ToBase64String(TicketSerializer.Default.Serialize(ticket));

    private static (string Issuer, string Subject) OwnerOf(AuthenticationTicket ticket) =>
        (ticket.Principal.FindFirstValue("iss") ?? throw new InvalidOperationException("A session needs an issuer."),
            ticket.Principal.FindFirstValue("sub") ?? throw new InvalidOperationException("A session needs a subject."));

    private static DateTimeOffset ExpiryOf(AuthenticationTicket ticket) =>
        ticket.Properties.ExpiresUtc ?? throw new InvalidOperationException("A session needs an expiry.");
}
