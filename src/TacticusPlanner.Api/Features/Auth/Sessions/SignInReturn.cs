using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;

namespace TacticusPlanner.Api.Features.Auth.Sessions;

/// <summary>Where a sign-in sends the browser back to, and how it says what happened (<c>sign-in-sessions</c>).</summary>
public static partial class SignInReturn
{
    public const string Success = "success";
    public const string Cancelled = "cancelled";
    public const string NoSession = "no_session";
    public const string Failed = "failed";

    /// <summary>The address on the web app for <paramref name="returnPath"/>, carrying the outcome. Anything that is not
    /// a path on the web app's own origin becomes its root, so a sign-in link cannot send players elsewhere.</summary>
    public static string Url(string webAppUrl, string? returnPath, string outcome, string? code = null)
    {
        var root = new Uri(webAppUrl);
        var target = returnPath is ['/', ..]
            && Uri.TryCreate(root, returnPath, out var resolved)
            && resolved.GetLeftPart(UriPartial.Authority) == root.GetLeftPart(UriPartial.Authority)
            // `/\host` resolves to the path `//host`, which the web app's router could read as another site.
            && !resolved.AbsolutePath.StartsWith("//", StringComparison.Ordinal)
                ? resolved
                : new Uri(root, "/");

        var parameters = new Dictionary<string, string?> { ["signIn"] = outcome };
        if (code is not null)
        {
            parameters["signInCode"] = code;
        }

        return QueryHelpers.AddQueryString(target.AbsoluteUri, parameters);
    }

    /// <summary>What a failed sign-in means to the player. <paramref name="error"/> is the protocol error, if any.</summary>
    public static string OutcomeOf(string? error, string? prompt) => error switch
    {
        "access_denied" => Cancelled,
        "login_required" or "interaction_required" or "consent_required" when prompt == "none" => NoSession,
        _ => Failed,
    };

    /// <summary>The protocol error plus Entra's AADSTS code, the form the web app reports. The provider's text can name
    /// the player, so it is left out.</summary>
    public static string? CodeOf(string? error, string? description)
    {
        if (error is null || !ProtocolError().IsMatch(error))
        {
            return null;
        }

        var aadsts = AadstsCode().Match(description ?? string.Empty);
        return aadsts.Success ? $"{error}:{aadsts.Value}" : error;
    }

    [GeneratedRegex("^[a-z_]{1,64}$")]
    private static partial Regex ProtocolError();

    [GeneratedRegex(@"AADSTS\d+")]
    private static partial Regex AadstsCode();
}
