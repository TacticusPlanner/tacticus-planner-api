using Microsoft.AspNetCore.Http.Features;
using TacticusPlanner.Domain.Profiles;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Auth;

/// <summary>
/// Resolves <see cref="PlannerDbContext"/>'s global query filter profile from the current request's
/// <see cref="HttpContext.Items"/>, where <see cref="CurrentProfileExtensions.SetCurrentProfile"/> stashes it once resolved.
/// Registered as a singleton (see <see cref="ICurrentProfileProvider"/> for why) — safe because
/// <see cref="IHttpContextAccessor"/> itself resolves the ambient request via <c>AsyncLocal</c>, so each
/// call here still reads the current request's own state rather than a stale/shared one.
/// </summary>
public sealed class HttpContextCurrentProfileProvider(IHttpContextAccessor accessor) : ICurrentProfileProvider
{
    /// <summary>Key <see cref="CurrentProfileExtensions.SetCurrentProfile"/> writes the resolved <see cref="ProfileId"/> under.</summary>
    public static readonly object ProfileIdItemKey = new();

    public ProfileId? ProfileId =>
        accessor.HttpContext?.Items.TryGetValue(ProfileIdItemKey, out var value) == true
            ? value as ProfileId?
            : null;
}

public static class CurrentProfileExtensions
{
    /// <summary>Makes the rest of this request act as <paramref name="id"/>.</summary>
    public static void SetCurrentProfile(this HttpContext httpContext, ProfileId id)
    {
        // Feeds PlannerDbContext's global query filters.
        httpContext.Items[HttpContextCurrentProfileProvider.ProfileIdItemKey] = id;
        // Azure Monitor maps enduser.id to UserAuthenticatedId and enduser.pseudo.id to UserId. The internal
        // profile id is pseudonymous — never the issuer/subject or anything that identifies the person.
        var userId = id.Value.ToString();
        httpContext.Features.Get<IHttpActivityFeature>()?.Activity
            .SetTag("enduser.id", userId)
            .SetTag("enduser.pseudo.id", userId);
    }
}
