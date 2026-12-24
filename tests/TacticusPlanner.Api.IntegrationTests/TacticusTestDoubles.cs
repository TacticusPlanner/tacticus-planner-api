using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Polly.Timeout;
using Refit;
using TacticusPlanner.Api.Features.V1Import;
using TacticusPlanner.TacticusApi;
using TacticusPlanner.TacticusApi.Models.Guild;
using TacticusPlanner.TacticusApi.Models.GuildRaid;
using TacticusPlanner.TacticusApi.Models.Player;

namespace TacticusPlanner.Api.IntegrationTests;

/// <summary>
/// Stands in for the upstream Tacticus game API so <see cref="TacticusApi.Features.TacticusIntegration.TacticusApiKeyValidator"/>
/// can be exercised without an outbound network call. <see cref="ValidKey"/> validates successfully; any other
/// value comes back as "invalid" (no player details), mirroring how the validator treats a 400/401/403/404 from
/// the real API.
/// </summary>
internal sealed class FakeTacticusApi : ITacticusApi
{
    // Guild scenarios are configured per-test (keyed by the guild API token each test makes up), unlike the
    // fixed Valid/ValidV2 player-sync constants above — Guild Phase 1 tests need far more varied rosters
    // (roles, member counts, malformed data) than a couple of hardcoded fixtures could express. Tokens are
    // unique per test (typically Guid-derived), and each factory owns its dictionaries.
    private readonly ConcurrentDictionary<string, GuildResponse> GuildResponsesByToken = new();
    private readonly ConcurrentDictionary<string, HttpStatusCode> GuildRejectionsByToken = new();
    private readonly ConcurrentDictionary<string, bool> GuildUnavailableTokens = new();
    private readonly ConcurrentDictionary<string, int> GuildCallsByToken = new();
    private readonly ConcurrentDictionary<string, PlayerResponse> PlayerResponsesByToken = new();
    private readonly ConcurrentDictionary<string, GuildRaidResponse> GuildRaidResponsesByToken = new();
    private readonly ConcurrentDictionary<string, HttpStatusCode> GuildRaidRejectionsByToken = new();
    private readonly ConcurrentDictionary<string, bool> GuildRaidUnavailableTokens = new();
    private readonly ConcurrentDictionary<string, int> GuildRaidCallsByToken = new();
    private readonly ConcurrentDictionary<string, TaskCompletionSource> GuildRaidGatesByToken = new();
    private readonly ConcurrentDictionary<(string Token, int Season), Func<Task<GuildRaidResponse>>> GuildRaidSeasonsByToken = new();
    private readonly ConcurrentDictionary<string, ConcurrentQueue<int>> GuildRaidSeasonCallsByToken = new();

    /// <summary>Registers the <see cref="GuildResponse"/> <see cref="GetGuildAsync"/> returns for
    /// <paramref name="guildApiToken"/>. Build the response via <see cref="BuildGuildResponse"/>.</summary>
    public void ConfigureGuildResponse(string guildApiToken, GuildResponse response) =>
        GuildResponsesByToken[guildApiToken] = response;

    /// <summary>Makes <see cref="GetGuildAsync"/> throw a Refit <see cref="ApiException"/> with the given
    /// status for <paramref name="guildApiToken"/> — simulates the Tacticus API rejecting a bad/expired/
    /// wrong-scope token (mirrors <see cref="GuildSyncService"/>'s 400/401/403/404 handling).</summary>
    public void ConfigureGuildRejection(string guildApiToken, HttpStatusCode statusCode) =>
        GuildRejectionsByToken[guildApiToken] = statusCode;

    /// <summary>Makes <see cref="GetGuildAsync"/> throw Refit's <see cref="ApiRequestException"/> for
    /// <paramref name="guildApiToken"/> — simulates the Tacticus API being unreachable.</summary>
    public void ConfigureGuildUnavailable(string guildApiToken) =>
        GuildUnavailableTokens[guildApiToken] = true;

    public int GuildCallCount(string guildApiToken) => GuildCallsByToken.GetValueOrDefault(guildApiToken);

    /// <summary>Builds a <see cref="GuildResponse"/> for <see cref="ConfigureGuildResponse"/> from a
    /// simple member tuple list, so tests don't have to construct the nested Tacticus wire types by hand.</summary>
    public static GuildResponse BuildGuildResponse(
        Guid guildId,
        string tag,
        string name,
        int level,
        params (Guid UserId, GuildRole Role, int Level, long? LastActivityOn)[] members
    )
    {
        return new GuildResponse
        {
            Guild = new Guild
            {
                GuildId = guildId,
                GuildTag = tag,
                Name = name,
                Level = level,
                Members = members
                    .Select(member => new TacticusApi.Models.Guild.GuildMember
                    {
                        UserId = member.UserId,
                        Role = member.Role,
                        Level = member.Level,
                        LastActivityOn = member.LastActivityOn,
                    })
                    .ToList(),
            },
        };
    }

    /// <summary>Also ends an outage set by <see cref="ConfigureGuildRaidUnavailable"/>.</summary>
    public void ConfigureGuildRaidResponse(string guildApiToken, GuildRaidResponse response)
    {
        GuildRaidResponsesByToken[guildApiToken] = response;
        GuildRaidUnavailableTokens.TryRemove(guildApiToken, out _);
    }

    public void ConfigureGuildRaidRejection(string guildApiToken, HttpStatusCode statusCode) =>
        GuildRaidRejectionsByToken[guildApiToken] = statusCode;

    public void ConfigureGuildRaidUnavailable(string guildApiToken) =>
        GuildRaidUnavailableTokens[guildApiToken] = true;

    public TaskCompletionSource ConfigureGuildRaidGate(string guildApiToken)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        GuildRaidGatesByToken[guildApiToken] = gate;
        return gate;
    }

    public int GuildRaidCallCount(string guildApiToken) =>
        GuildRaidCallsByToken.GetValueOrDefault(guildApiToken);

    /// <summary>Tacticus' 403 body for a key it does not know.</summary>
    public const string UnknownKeyBody =
        """{"timestamp":1798028001330,"status":403,"error":"Forbidden","message":"Access Denied","path":"/api/v1/player"}""";

    /// <summary>Tacticus' 403 body for a known key without the scope the call needs.</summary>
    public const string MissingScopeBody = """{"type":"FORBIDDEN","code":2}""";

    internal static async Task<ApiException> CreateGuildApiExceptionAsync(HttpStatusCode statusCode, string? body = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.tacticusgame.com/guild");
        using var response = new HttpResponseMessage(statusCode)
        {
            RequestMessage = request,
            Content = body is null ? null : new StringContent(body, Encoding.UTF8, "application/json"),
        };
        return await ApiException.Create(request, HttpMethod.Post, response, new RefitSettings());
    }

    public const string ValidKey = "valid-tacticus-api-key";
    public const string PlayerName = "TestPlayer";
    public const int PowerLevel = 12345;

    /// <summary>Same player identity as <see cref="ValidKey"/> but a different <c>configHash</c> and unit
    /// progression, so player-sync tests can exercise the "data changed" path deterministically.</summary>
    public const string ValidKeyV2 = "valid-tacticus-api-key-v2";

    public const string ConfigHashV1 = "config-hash-v1";
    public const string ConfigHashV2 = "config-hash-v2";
    public const long LastUpdatedOnV1 = 1_780_000_000;

    /// <summary>A real catalog character id used as a locked-unit inventory shard fixture.</summary>
    public const string LockedCharacterUnitId = "astraCreed";

    /// <summary>Real catalog character id (Ultramarines core character, see campaign-battles-indomitus.json).</summary>
    public const string CharacterUnitId = "ultraTigurius";

    /// <summary>Catalog campaign group id realigned to the Tacticus API's own id (see ADR 0007 / GameCatalogDatasets).</summary>
    public const string CampaignId = "campaign1";

    /// <summary>A campaign-event id — also a real catalog groupId (see GameCatalogDatasets.CampaignBattleGroups'
    /// remarks: eventCampaign1 -> death-guard-vs-admech).</summary>
    public const string EventCampaignId = "eventCampaign1";

    /// <summary>Registers a player response independently of the token, configuration hash, freshness
    /// timestamp, and content. Tests use unique tokens, so fixtures do not leak between tests.</summary>
    public void ConfigurePlayerResponse(string personalApiToken, PlayerResponse response) =>
        PlayerResponsesByToken[personalApiToken] = response;

    public static PlayerResponse BuildPlayerResponse(
        string configHash = ConfigHashV1,
        long lastUpdatedOn = LastUpdatedOnV1,
        int progressionIndex = 11,
        int xp = 200000,
        int rank = 12,
        int unitShards = 59,
        int? lockedCharacterShards = null)
    {
        var details = new PlayerDetails { Name = PlayerName, PowerLevel = PowerLevel };

        var unit = new Unit
        {
            Id = CharacterUnitId,
            Name = "Tigurius",
            ProgressionIndex = progressionIndex,
            Xp = xp,
            XpLevel = 35,
            Rank = rank,
            Shards = unitShards,
            MythicShards = 0,
            Abilities = [new Ability { Id = "StormOfWrath", Level = 35 }],
            Upgrades = [0, 2, 4],
            Items = [],
        };

        var campaign = new CampaignProgress
        {
            Id = CampaignId,
            Name = "Indomitus",
            Type = "Standard",
            Battles = [new CampaignLevel { BattleIndex = 0, AttemptsLeft = 3, AttemptsUsed = 0 }],
        };

        var eventCampaign = new CampaignProgress
        {
            Id = EventCampaignId,
            Name = string.Empty,
            Type = "Standard",
            Battles = [new CampaignLevel { BattleIndex = 0, AttemptsLeft = 10, AttemptsUsed = 0 }],
        };

        var response = new PlayerResponse
        {
            Player = new Player
            {
                Details = details!,
                Units = [unit],
                Inventory = new Inventory
                {
                    Upgrades = [],
                    Shards = lockedCharacterShards is { } shardAmount
                        ? [new Shard { Id = LockedCharacterUnitId, Name = "Creed", Amount = shardAmount }]
                        : [],
                    MythicShards = [],
                    XpBooks = [],
                    AbilityBadges = new AbilityBadges { Imperial = [], Xenos = [], Chaos = [] },
                    Components = [],
                    ForgeBadges = [],
                    Orbs = new Orbs { Imperial = [], Xenos = [], Chaos = [] },
                    Items = [],
                    RequisitionOrders = new RequisitionOrders { Regular = 5, Blessed = 1 },
                    ResetStones = 2,
                },
                Progress = new Progress
                {
                    Campaigns = [campaign, eventCampaign],
                    LegendaryEvents = [],
                },
            },
            Metadata = new Metadata
            {
                ConfigHash = configHash,
                LastUpdatedOn = lastUpdatedOn,
                Scopes = ["Player"],
            },
        };

        return response;
    }

    private readonly ConcurrentDictionary<string, (TaskCompletionSource Reached, TaskCompletionSource Release)> playerHolds = new();

    /// <summary>Makes the next <see cref="GetPlayerAsync"/> call for the token resolve its response, signal
    /// <c>Reached</c>, and then wait for <c>Release</c> — a slow upstream response.</summary>
    public (TaskCompletionSource Reached, TaskCompletionSource Release) HoldNextPlayerCall(string personalApiToken)
    {
        var hold = (new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        playerHolds[personalApiToken] = hold;
        return hold;
    }

    private readonly ConcurrentDictionary<string, bool> timingOutPlayers = new();

    /// <summary>Makes every later <see cref="GetPlayerAsync"/> call for the token time out, as the resilience
    /// handler's timeout surfaces through Refit.</summary>
    public void ConfigurePlayerTimeout(string personalApiToken) => timingOutPlayers[personalApiToken] = true;

    private readonly ConcurrentDictionary<string, (HttpStatusCode StatusCode, string? Body)> PlayerRejectionsByToken = new();

    /// <summary>Makes every later <see cref="GetPlayerAsync"/> call for the token throw a Refit
    /// <see cref="ApiException"/> with <paramref name="statusCode"/>, as Tacticus does for a key it no longer
    /// accepts (403) after the key was saved.</summary>
    public void ConfigurePlayerRejection(string personalApiToken, HttpStatusCode statusCode, string? body = null) =>
        PlayerRejectionsByToken[personalApiToken] = (statusCode, body);

    // Refit wraps every failure before a response arrives (connection error, timeout) in ApiRequestException,
    // which is not an ApiException.
    private static ApiRequestException TransportFailure(Exception inner) =>
        new(new HttpRequestMessage(HttpMethod.Get, "https://api.tacticusgame.com/"), HttpMethod.Get, new RefitSettings(), inner);

    public async Task<PlayerResponse> GetPlayerAsync(string personalApiToken, CancellationToken cancellationToken = default)
    {
        if (timingOutPlayers.ContainsKey(personalApiToken))
            throw TransportFailure(new TimeoutRejectedException("Simulated Tacticus API timeout."));
        if (PlayerRejectionsByToken.TryGetValue(personalApiToken, out var rejection))
            throw await CreateGuildApiExceptionAsync(rejection.StatusCode, rejection.Body);

        var response = ResolvePlayerResponse(personalApiToken);
        if (playerHolds.TryRemove(personalApiToken, out var hold))
        {
            hold.Reached.TrySetResult();
            await hold.Release.Task.WaitAsync(cancellationToken);
        }

        return response;
    }

    private PlayerResponse ResolvePlayerResponse(string personalApiToken)
    {
        if (PlayerResponsesByToken.TryGetValue(personalApiToken, out var configuredResponse))
        {
            return configuredResponse;
        }

        if (personalApiToken == ValidKey)
        {
            return BuildPlayerResponse();
        }

        if (personalApiToken == ValidKeyV2)
        {
            return BuildPlayerResponse(
                configHash: ConfigHashV2,
                progressionIndex: 12,
                xp: 210000,
                rank: 13);
        }

        return new PlayerResponse { Player = new Player { Details = null! } };
    }

    public async Task<GuildResponse> GetGuildAsync(string guildApiToken, CancellationToken cancellationToken = default)
    {
        GuildCallsByToken.AddOrUpdate(guildApiToken, 1, (_, count) => count + 1);
        if (GuildUnavailableTokens.ContainsKey(guildApiToken))
        {
            throw TransportFailure(new HttpRequestException("Simulated Tacticus API outage."));
        }

        if (GuildRejectionsByToken.TryGetValue(guildApiToken, out var statusCode))
        {
            throw await CreateGuildApiExceptionAsync(statusCode);
        }

        if (GuildResponsesByToken.TryGetValue(guildApiToken, out var response))
        {
            return response;
        }

        throw new InvalidOperationException(
            $"No guild response configured for token '{guildApiToken}'. Call FakeTacticusApi.ConfigureGuildResponse first."
        );
    }

    public async Task<GuildRaidResponse> GetGuildRaidsAsync(
        string guildApiToken,
        CancellationToken cancellationToken = default)
    {
        GuildRaidCallsByToken.AddOrUpdate(guildApiToken, 1, (_, count) => count + 1);
        if (GuildRaidGatesByToken.TryGetValue(guildApiToken, out var gate))
        {
            await gate.Task.WaitAsync(cancellationToken);
        }
        if (GuildRaidUnavailableTokens.ContainsKey(guildApiToken))
        {
            throw TransportFailure(new HttpRequestException("Simulated Guild Raid API outage."));
        }
        if (GuildRaidRejectionsByToken.TryGetValue(guildApiToken, out var statusCode))
        {
            throw await CreateGuildApiExceptionAsync(statusCode);
        }
        if (GuildRaidResponsesByToken.TryGetValue(guildApiToken, out var response))
        {
            return response;
        }
        // Registration checks a new key can read raids and ignores the body, so an unconfigured token passes.
        return new GuildRaidResponse();
    }

    /// <summary>Forgets calls made so far, so a test can count refreshes without the one registration makes.</summary>
    public void ResetGuildRaidCallCount(string guildApiToken) => GuildRaidCallsByToken.TryRemove(guildApiToken, out _);

    /// <summary>What one past season answers; throw to simulate an upstream failure.</summary>
    public void ConfigureGuildRaidSeason(string guildApiToken, int season, Func<Task<GuildRaidResponse>> answer) =>
        GuildRaidSeasonsByToken[(guildApiToken, season)] = answer;

    public void ConfigureGuildRaidSeason(string guildApiToken, GuildRaidResponse response) =>
        ConfigureGuildRaidSeason(guildApiToken, response.Season, () => Task.FromResult(response));

    public void ConfigureGuildRaidSeasonRejection(string guildApiToken, int season, HttpStatusCode statusCode) =>
        ConfigureGuildRaidSeason(
            guildApiToken, season, async () => throw await CreateGuildApiExceptionAsync(statusCode));

    /// <summary>The past seasons requested for <paramref name="guildApiToken"/>, in order.</summary>
    public IReadOnlyList<int> GuildRaidSeasonCalls(string guildApiToken) =>
        GuildRaidSeasonCallsByToken.TryGetValue(guildApiToken, out var calls) ? [.. calls] : [];

    public Task<GuildRaidResponse> GetGuildRaidBySeasonAsync(
        string guildApiToken,
        int season,
        CancellationToken cancellationToken = default
    )
    {
        GuildRaidSeasonCallsByToken.GetOrAdd(guildApiToken, _ => new()).Enqueue(season);
        return GuildRaidSeasonsByToken.TryGetValue((guildApiToken, season), out var answer)
            ? answer().WaitAsync(cancellationToken)
            : throw new InvalidOperationException($"No Guild Raid season {season} configured for '{guildApiToken}'.");
    }
}

/// <summary>
/// Stands in for the legacy V1 planner backend so <see cref="ImportV1ProfileEndpoint"/> can be exercised without
/// an outbound network call.
/// </summary>
internal sealed class FakeTacticusV1Client : ITacticusV1Client
{
    public const string ValidUsername = "v1-user";
    public const string ValidPassword = "v1-password";

    // Per-test configurable profiles (goal-import tests need arbitrary V1Goal lists that don't fit the
    // fixed named fixtures below) — keyed by a caller-chosen username, always authenticated with
    // ValidPassword. Tests use a unique username (typically Guid-derived) so fixtures don't leak.
    private readonly ConcurrentDictionary<string, TacticusV1Profile> ConfiguredProfiles = new();

    public string ConfigureProfile(TacticusV1Profile profile)
    {
        var username = $"v1-configured-{Guid.NewGuid()}";
        ConfiguredProfiles[username] = profile;
        return username;
    }
    public const string UsernameWithoutTacticusKey = "v1-user-no-key";
    public const string UsernameWithGoals = "v1-user-with-goals";
    public const string UsernameWithOnslaught = "v1-user-with-onslaught";
    public const string UsernameWithInvalidOnslaught = "v1-user-with-invalid-onslaught";
    public const string UsernameWithCampaignEvents = "v1-user-with-campaign-events";
    public const string UsernameWithInvalidCampaignEvents = "v1-user-with-invalid-campaign-events";
    public const string TacticusUserId = "0b7e4a52-6f1d-4c3e-9a8b-2d5f7c9e1a34";

    private const string AccessToken = "v1-access-token-for-" + ValidUsername;
    private const string AccessTokenNoKey = "v1-access-token-for-" + UsernameWithoutTacticusKey;
    private const string AccessTokenWithGoals = "v1-access-token-for-" + UsernameWithGoals;
    private const string AccessTokenWithOnslaught = "v1-access-token-for-" + UsernameWithOnslaught;
    private const string AccessTokenWithInvalidOnslaught = "v1-access-token-for-" + UsernameWithInvalidOnslaught;
    private const string AccessTokenWithCampaignEvents = "v1-access-token-for-" + UsernameWithCampaignEvents;
    private const string AccessTokenWithInvalidCampaignEvents = "v1-access-token-for-" + UsernameWithInvalidCampaignEvents;

    public Task<string?> LoginAsync(string username, string password, CancellationToken cancellationToken)
    {
        if (password != ValidPassword)
        {
            return Task.FromResult<string?>(null);
        }

        if (ConfiguredProfiles.ContainsKey(username))
        {
            return Task.FromResult<string?>("v1-access-token-for-" + username);
        }

        return username switch
        {
            ValidUsername => Task.FromResult<string?>(AccessToken),
            UsernameWithoutTacticusKey => Task.FromResult<string?>(AccessTokenNoKey),
            UsernameWithGoals => Task.FromResult<string?>(AccessTokenWithGoals),
            UsernameWithOnslaught => Task.FromResult<string?>(AccessTokenWithOnslaught),
            UsernameWithInvalidOnslaught => Task.FromResult<string?>(AccessTokenWithInvalidOnslaught),
            UsernameWithCampaignEvents => Task.FromResult<string?>(AccessTokenWithCampaignEvents),
            UsernameWithInvalidCampaignEvents => Task.FromResult<string?>(AccessTokenWithInvalidCampaignEvents),
            _ => Task.FromResult<string?>(null),
        };
    }

    public Task<TacticusV1Profile?> GetProfileAsync(string accessToken, CancellationToken cancellationToken)
    {
        if (accessToken.StartsWith("v1-access-token-for-v1-configured-", StringComparison.Ordinal))
        {
            var username = accessToken["v1-access-token-for-".Length..];
            return Task.FromResult<TacticusV1Profile?>(
                ConfiguredProfiles.TryGetValue(username, out var profile) ? profile : null);
        }

        return accessToken switch
        {
            AccessToken => Task.FromResult<TacticusV1Profile?>(
                new TacticusV1Profile(FakeTacticusApi.ValidKey, TacticusUserId)
            ),
            AccessTokenNoKey => Task.FromResult<TacticusV1Profile?>(new TacticusV1Profile(null, null)),
            AccessTokenWithGoals => Task.FromResult<TacticusV1Profile?>(
                new TacticusV1Profile(
                    null,
                    null,
                    null,
                    [
                        new V1Goal(
                            "rank-1",
                            "Bellator",
                            1,
                            1,
                            true,
                            "Imported note",
                            1,
                            false,
                            0,
                            3,
                            false,
                            0,
                            null,
                            null,
                            null,
                            null,
                            null,
                            null,
                            null
                        ),
                        new V1Goal(
                            "material-1",
                            "Bellator",
                            6,
                            2,
                            false,
                            null,
                            null,
                            null,
                            null,
                            null,
                            null,
                            null,
                            null,
                            null,
                            null,
                            null,
                            null,
                            null,
                            null
                        ),
                    ],
                    V1OnslaughtImportData.Missing(),
                    V1CampaignEventProgressImportData.Missing()
                )
            ),
            AccessTokenWithOnslaught => Task.FromResult<TacticusV1Profile?>(
                new TacticusV1Profile(
                    null,
                    null,
                    null,
                    [],
                    V1OnslaughtImportData.Valid(new V1OnslaughtProgress(
                        new("Gold", 2),
                        new("Diamond", 4),
                        new("Silver", 3)
                    )),
                    V1CampaignEventProgressImportData.Missing()
                )
            ),
            AccessTokenWithInvalidOnslaught => Task.FromResult<TacticusV1Profile?>(
                new TacticusV1Profile(null, null, null, [], V1OnslaughtImportData.Invalid(),
                    V1CampaignEventProgressImportData.Missing())
            ),
            AccessTokenWithCampaignEvents => Task.FromResult<TacticusV1Profile?>(
                new TacticusV1Profile(null, null, null, [], V1OnslaughtImportData.Missing(),
                    V1CampaignEventProgressImportData.Valid(
                    [
                        new("eventCampaign1", "Standard", 12),
                        new("eventCampaign1", "Extremis", 7),
                    ]))
            ),
            AccessTokenWithInvalidCampaignEvents => Task.FromResult<TacticusV1Profile?>(
                new TacticusV1Profile(null, null, null, [], V1OnslaughtImportData.Missing(),
                    V1CampaignEventProgressImportData.Invalid())
            ),
            _ => Task.FromResult<TacticusV1Profile?>(null),
        };
    }
}
