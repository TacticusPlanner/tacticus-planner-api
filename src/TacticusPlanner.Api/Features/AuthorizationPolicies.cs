using System.Security.Claims;

namespace TacticusPlanner.Api.Features;

public static class AuthorizationPolicies
{
    /// <summary>Whether the token behind <paramref name="claims"/> was granted this API's delegated scope.</summary>
    public static bool GrantsAccessAsUser(IEnumerable<Claim> claims) =>
        claims
            .Where(claim => claim.Type == "scp")
            .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Contains("access_as_user", StringComparer.Ordinal);

    public const string AccessAsUser = "AccessAsUser";
}
