using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Api.Features.Auth.Sessions;
using TacticusPlanner.Api.Features.CurrentUser;

namespace TacticusPlanner.Api.IntegrationTests;

/// <summary>Signing in through the API (<c>sign-in-sessions</c>).</summary>
public sealed class SignInSessionTests : IAsyncDisposable
{
    private readonly SignInApi api = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => api.DisposeAsync();

    [Fact]
    public async Task SigningInReturnsToTheWebAppWithASession()
    {
        var browser = api.Browser();

        var request = await api.StartAsync(browser, "?returnPath=%2Fplan%2Fgoals%3Ftab%3Done&loginHint=player%40example.com&prompt=create");
        var response = await SignInApi.CallbackAsync(browser, request, "code=one-time-code");

        Assert.Equal("code", request["response_type"]);
        Assert.Equal("S256", request["code_challenge_method"]);
        Assert.Equal("https://api.example/api/v1/auth/callback", request["redirect_uri"]);
        Assert.Equal("openid profile email api://planner/access_as_user", request["scope"]);
        Assert.Equal("create", request["prompt"]);
        Assert.Equal("player@example.com", request["login_hint"]);
        Assert.Equal("one-time-code", api.LastTokenRequest["code"]);
        Assert.Equal("secret", api.LastTokenRequest["client_secret"]);
        Assert.Equal("https://api.example/api/v1/auth/callback", api.LastTokenRequest["redirect_uri"]);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("https://web.example/plan/goals?tab=one&signIn=success", response.Headers.Location!.AbsoluteUri);
        Assert.Contains("httponly", SessionCookieHeader(response), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", SessionCookieHeader(response), StringComparison.OrdinalIgnoreCase);

        var session = await ReadSessionAsync(browser);
        Assert.Equal(
            new SessionAccountResponse(
                "11111111-1111-1111-1111-111111111111.22222222-2222-2222-2222-222222222222",
                "11111111-1111-1111-1111-111111111111",
                "player@example.com",
                "player@example.com",
                SessionSignInMethod.Email),
            session);
    }

    [Fact]
    public async Task APlayerKeepsTheAccountTheyHadWithABearerToken()
    {
        var bearer = api.Browser(sendHeader: false);
        bearer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", api.AccessToken());
        var before = await ReadAccountAsync(bearer);

        var browser = api.Browser();
        await api.SignInAsync(browser);

        Assert.Equal(before.ApplicationUserId, (await ReadAccountAsync(browser)).ApplicationUserId);
    }

    [Fact]
    public async Task AGoogleAccountHasNoGeneratedAddress()
    {
        api.AccessTokenOverrides["preferred_username"] = "11111111-1111-1111-1111-111111111111@tenant.example";
        api.IdTokenOverrides["email"] = "";
        var browser = api.Browser();
        await api.SignInAsync(browser);

        var session = await ReadSessionAsync(browser);

        Assert.Equal(SessionSignInMethod.Google, session!.SignInMethod);
        Assert.Null(session.Email);
    }

    [Fact]
    public async Task TheUsernameMayComeFromTheIdToken()
    {
        api.AccessTokenOverrides["preferred_username"] = null;
        api.IdTokenOverrides["preferred_username"] = "from-id-token@example.com";
        var browser = api.Browser();
        await api.SignInAsync(browser);

        Assert.Equal("from-id-token@example.com", (await ReadSessionAsync(browser))!.Username);
    }

    [Theory]
    [InlineData("%2F%2Fevil.example")]
    [InlineData("%2F%5Cevil.example")]
    [InlineData("https%3A%2F%2Fevil.example")]
    [InlineData("javascript%3Aalert(1)")]
    public async Task AReturnPathOutsideTheWebAppIsReplaced(string returnPath)
    {
        var response = await api.SignInAsync(api.Browser(), $"?returnPath={returnPath}");

        Assert.Equal("https://web.example/?signIn=success", response.Headers.Location!.AbsoluteUri);
    }

    [Theory]
    [InlineData("", "error=access_denied&error_description=AADSTS65004%3A+player%40example.com+declined", "signIn=cancelled&signInCode=access_denied:AADSTS65004")]
    [InlineData("&prompt=none", "error=login_required&error_description=AADSTS50058%3A+none", "signIn=no_session&signInCode=login_required:AADSTS50058")]
    [InlineData("", "error=login_required", "signIn=failed&signInCode=login_required")]
    [InlineData("", "error=%3Cscript%3E&error_description=text", "signIn=failed")]
    public async Task AFailureReturnsToThePageItStartedFrom(string query, string answer, string outcome)
    {
        var browser = api.Browser();
        var request = await api.StartAsync(browser, $"?returnPath=%2Fhome{query}");

        var response = await SignInApi.CallbackAsync(browser, request, answer);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal($"https://web.example/home?{outcome}", Uri.UnescapeDataString(response.Headers.Location!.AbsoluteUri));
        Assert.Null(await ReadSessionAsync(browser));
    }

    [Fact]
    public async Task ACallbackFromAnotherBrowserIsRefused()
    {
        var request = await api.StartAsync(api.Browser());
        var other = api.Browser();

        var response = await SignInApi.CallbackAsync(other, request, "code=one-time-code");

        Assert.Equal("https://web.example/?signIn=failed", response.Headers.Location!.AbsoluteUri);
        Assert.Null(await ReadSessionAsync(other));
    }

    [Theory]
    [InlineData("aud", "api://something-else")]
    [InlineData("scp", "other_scope")]
    public async Task AnAccessTokenThisApiWouldRefuseStartsNoSession(string claim, string value)
    {
        api.AccessTokenOverrides[claim] = value;
        var browser = api.Browser();

        var response = await api.SignInAsync(browser);

        Assert.Equal("https://web.example/?signIn=failed", response.Headers.Location!.AbsoluteUri);
        Assert.Null(await ReadSessionAsync(browser));
    }

    [Fact]
    public async Task ARefusedClientSecretReturnsItsCode()
    {
        api.TokenError = """{"error":"invalid_client","error_description":"AADSTS7000222: The secret has expired."}""";

        var response = await api.SignInAsync(api.Browser());

        Assert.Equal(
            "https://web.example/?signIn=failed&signInCode=invalid_client:AADSTS7000222",
            Uri.UnescapeDataString(response.Headers.Location!.AbsoluteUri));
    }

    [Fact]
    public async Task TheProvidersTextIsNotLogged()
    {
        const string Description = "AADSTS65001%3A+someone%40example.com+has+not+consented";
        var browser = api.Browser();
        var refused = await api.StartAsync(browser);
        await SignInApi.CallbackAsync(browser, refused, $"error=consent_required&error_description={Description}");
        api.TokenError = """{"error":"invalid_grant","error_description":"AADSTS50076: someone@example.com needs MFA."}""";
        await api.SignInAsync(browser);

        Assert.Contains(api.Logs.Lines, line => line.Contains("Sign-in failed: consent_required:AADSTS65001", StringComparison.Ordinal));
        Assert.Contains(api.Logs.Lines, line => line.Contains("Sign-in failed: invalid_grant:AADSTS50076", StringComparison.Ordinal));
        // The request line holds the callback's whole query and is only logged in development.
        Assert.DoesNotContain(api.Logs.Lines, line => line.Contains("someone@example.com", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ASessionThatCannotBeSavedReturnsToTheWebApp()
    {
        await FailOnAsync("insert");
        var browser = api.Browser();

        var response = await api.SignInAsync(browser, "?returnPath=%2Fhome");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("https://web.example/home?signIn=failed", response.Headers.Location!.AbsoluteUri);
        Assert.Null(await ReadSessionAsync(browser));
    }

    [Fact]
    public async Task AFailedCleanUpDoesNotFailTheSignIn()
    {
        var browser = api.Browser();
        await api.SignInAsync(browser);
        await FailOnAsync("delete");

        var response = await api.SignInAsync(browser);

        Assert.Equal("https://web.example/?signIn=success", response.Headers.Location!.AbsoluteUri);
        Assert.NotNull(await ReadSessionAsync(browser));
    }

    [Fact]
    public async Task AFailedRenewalDoesNotFailTheRequest()
    {
        var browser = api.Browser();
        await api.SignInAsync(browser);
        var expiry = await ReadExpiryAsync();
        await FailOnAsync("update");

        api.Clock.Shift = TimeSpan.FromDays(2);
        await ReadAccountAsync(browser);
        Assert.Equal(expiry, await ReadExpiryAsync());

        await api.WithDbAsync(db => db.Database.ExecuteSqlRawAsync("drop trigger fail on sign_in_sessions", Ct));
        await ReadAccountAsync(browser);
        Assert.True(await ReadExpiryAsync() > expiry);
    }

    [Fact]
    public async Task ACookieWithoutTheHeaderIsAnonymous()
    {
        var cookie = await SignInAndCopyCookieAsync(api.Browser());
        var forged = api.WithCookie(cookie, sendHeader: false);

        Assert.Equal(HttpStatusCode.Unauthorized, (await forged.GetAsync("/api/v1/account", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await forged.PostAsync("/api/v1/auth/logout", null, Ct)).StatusCode);
        Assert.NotNull(await ReadSessionAsync(api.WithCookie(cookie)));
    }

    [Fact]
    public async Task ARejectedBearerTokenDoesNotFallBackToTheCookie()
    {
        var client = api.WithCookie(await SignInAndCopyCookieAsync(api.Browser()));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "not-a-token");

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/account", Ct)).StatusCode);
    }

    [Fact]
    public async Task ASessionInUseIsRenewedDailyAndNeverEnds()
    {
        var browser = api.Browser();
        await api.SignInAsync(browser);

        api.Clock.Shift = TimeSpan.FromHours(23);
        Assert.False((await browser.GetAsync("/api/v1/auth/session", Ct)).Headers.Contains("Set-Cookie"));

        for (var day = 6; day <= 180; day += 6)
        {
            api.Clock.Shift = TimeSpan.FromDays(day);
            var response = await browser.GetAsync("/api/v1/account", Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var expires = api.Clock.GetUtcNow().AddDays(90).ToString("ddd, dd MMM yyyy", CultureInfo.InvariantCulture);
            Assert.Contains($"expires={expires}", SessionCookieHeader(response), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ASessionEndsAfter90DaysAwayAndIsDeletedAtTheNextSignIn()
    {
        var cookie = await SignInAndCopyCookieAsync(api.Browser());

        api.Clock.Shift = TimeSpan.FromDays(89);
        Assert.Equal(1, await CountSessionsAsync());
        api.Clock.Shift = TimeSpan.FromDays(91);
        await api.SignInAsync(api.Browser());
        Assert.Equal(1, await CountSessionsAsync());

        Assert.Equal(HttpStatusCode.Unauthorized, (await api.WithCookie(cookie).GetAsync("/api/v1/account", Ct)).StatusCode);
    }

    [Fact]
    public async Task SigningOutEndsThisSessionOnly()
    {
        var phone = api.Browser();
        await api.SignInAsync(phone);
        var laptop = api.Browser();
        var copied = await SignInAndCopyCookieAsync(laptop);

        var response = await laptop.PostAsync("/api/v1/auth/logout", null, Ct);

        var body = await response.Content.ReadFromJsonAsync<LogoutResponse>(Ct);
        Assert.Equal(
            "https://issuer.example/logout?client_id=web-client&post_logout_redirect_uri=https://web.example&logout_hint=opaque-hint",
            Uri.UnescapeDataString(body!.EndSessionUrl!));
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.WithCookie(copied).GetAsync("/api/v1/account", Ct)).StatusCode);
        Assert.Null(await ReadSessionAsync(laptop));
        Assert.NotNull(await ReadSessionAsync(phone));
        Assert.Equal(HttpStatusCode.OK, (await laptop.PostAsync("/api/v1/auth/logout", null, Ct)).StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeletingTheAccountEndsEverySession(bool hasProfile)
    {
        var phone = api.Browser();
        await api.SignInAsync(phone);
        var laptop = api.Browser();
        await api.SignInAsync(laptop);
        if (hasProfile)
        {
            await ReadAccountAsync(phone);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await phone.DeleteAsync("/api/v1/account", Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await laptop.GetAsync("/api/v1/account", Ct)).StatusCode);
        Assert.Equal(0, await CountSessionsAsync());
    }

    [Fact]
    public async Task SigningInAsAnotherPlayerReplacesTheSession()
    {
        var browser = api.Browser();
        var copied = await SignInAndCopyCookieAsync(browser);
        var first = await ReadAccountAsync(browser);

        api.Subject = "another-player";
        await api.SignInAsync(browser);

        Assert.NotEqual(first.ApplicationUserId, (await ReadAccountAsync(browser)).ApplicationUserId);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.WithCookie(copied).GetAsync("/api/v1/account", Ct)).StatusCode);
        Assert.Equal(["another-player"], await api.WithDbAsync(db => db.SignInSessions.Select(row => row.Subject).ToListAsync(Ct)));
    }

    [Fact]
    public async Task TheDatabaseHoldsNoUsableSecret()
    {
        var cookie = await SignInAndCopyCookieAsync(api.Browser());

        var row = await api.WithDbAsync(db => db.Database
            .SqlQueryRaw<string>("select row_to_json(s)::text as \"Value\" from sign_in_sessions s").SingleAsync(Ct));
        var key = await api.WithDbAsync(db => db.Database
            .SqlQueryRaw<string>("select xml as \"Value\" from data_protection_keys").FirstAsync(Ct));
        var ticket = await api.WithDbAsync(async db =>
            Encoding.UTF8.GetString(Convert.FromBase64String((await db.SignInSessions.SingleAsync(Ct)).Ticket)));

        Assert.DoesNotContain("player@example.com", row, StringComparison.Ordinal);
        Assert.DoesNotContain(cookie.Split('=', 2)[1], row, StringComparison.Ordinal);
        Assert.Contains("encryptedKey", key, StringComparison.Ordinal);
        Assert.DoesNotContain("masterKey", key, StringComparison.Ordinal);
        Assert.Contains("player@example.com", ticket, StringComparison.Ordinal);
        Assert.DoesNotContain("eyJ", ticket, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutSettingsTheWebAppIsToldToSignInItself()
    {
        await using var factory = new PlannerApiFactory();
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/auth/login", Ct)).StatusCode);
        Assert.Equal(
            new SessionResponse(null, CanSignIn: false),
            await client.GetFromJsonAsync<SessionResponse>("/api/v1/auth/session", Ct));
    }

    /// <summary>Makes the database refuse one kind of command on the sessions table.</summary>
    private Task<int> FailOnAsync(string command)
    {
        var sql = "create function fail() returns trigger language plpgsql as $$ begin raise exception 'refused'; end $$; "
            + $"create trigger fail before {command} on sign_in_sessions for each statement execute function fail()";
        return api.WithDbAsync(db => db.Database.ExecuteSqlRawAsync(sql, Ct));
    }

    private Task<DateTimeOffset> ReadExpiryAsync() =>
        api.WithDbAsync(db => db.SignInSessions.Select(row => row.ExpiresAt).SingleAsync(Ct));

    private static string SessionCookieHeader(HttpResponseMessage response) =>
        Assert.Single(response.Headers.GetValues("Set-Cookie"), value => value.StartsWith("tp-session=", StringComparison.Ordinal));

    private async Task<string> SignInAndCopyCookieAsync(HttpClient browser) =>
        SessionCookieHeader(await api.SignInAsync(browser)).Split(';')[0];

    private static async Task<SessionAccountResponse?> ReadSessionAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/v1/auth/session", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("no-store", response.Headers.CacheControl!.ToString(), StringComparison.Ordinal);
        var body = await response.Content.ReadFromJsonAsync<SessionResponse>(Ct);
        Assert.True(body!.CanSignIn);
        return body.Session;
    }

    private static async Task<CurrentUserResponse> ReadAccountAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/v1/account", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CurrentUserResponse>(Ct))!;
    }

    private Task<int> CountSessionsAsync() => api.WithDbAsync(db => db.SignInSessions.CountAsync(Ct));
}
