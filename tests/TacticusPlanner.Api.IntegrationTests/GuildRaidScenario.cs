using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.Api.Features.TacticusIntegration;
using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Persistence;
using TacticusPlanner.Persistence.Encryption;
using TacticusPlanner.TacticusApi.Models.GuildRaid;
using TacticusPlanner.TacticusApi.Models.Shared;
using UpstreamRole = TacticusPlanner.TacticusApi.Models.Guild.GuildRole;

namespace TacticusPlanner.Api.IntegrationTests;

/// <summary>A registered guild with one linked account per role, and stored raid seasons for it
/// (<c>guild-raid-access</c>, <c>guild-raid-performance</c>).</summary>
internal sealed class GuildRaidScenario
{
    private readonly PlannerApiFactory factory;

    private GuildRaidScenario(
        PlannerApiFactory factory, Account leader, IReadOnlyList<Account> members, string tag, string token)
    {
        this.factory = factory;
        Leader = leader;
        Members = members;
        Tag = tag;
        Token = token;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public Account Leader { get; }

    /// <summary>One account per role passed to <see cref="CreateAsync"/>, in that order.</summary>
    public IReadOnlyList<Account> Members { get; }

    public string Tag { get; }

    /// <summary>The guild API token the fake Tacticus API answers for.</summary>
    public string Token { get; }

    public sealed record Account(HttpClient Client, Guid TacticusUserId);

    /// <summary>One stored hit, as the Tacticus API reports it.</summary>
    public sealed record Hit(
        Guid Player,
        int Damage,
        Rarity Rarity = Rarity.Legendary,
        string UnitId = "guildBossAvatarMortarion:3",
        EncounterType Encounter = EncounterType.Boss,
        int EncounterIndex = 0,
        DamageType DamageType = DamageType.Battle,
        int RemainingHp = 1,
        string[]? Heroes = null,
        string? MachineOfWar = null,
        int Tier = 3,
        int Set = 0);

    /// <summary>Registers a guild led by a new account, with one new account per role in <paramref name="roles"/>.
    /// Only the Leader is verified (by the key).</summary>
    public static Task<GuildRaidScenario> CreateAsync(PlannerApiFactory factory, params UpstreamRole[] roles) =>
        CreateAsync(factory, [], roles);

    /// <param name="servedSeasons">The <c>guildRaidSeasons</c> the guild response lists.</param>
    public static async Task<GuildRaidScenario> CreateAsync(
        PlannerApiFactory factory, int[] servedSeasons, params UpstreamRole[] roles)
    {
        var leader = await AccountAsync(factory);
        var members = new List<Account>();
        foreach (var _ in roles)
        {
            members.Add(await AccountAsync(factory));
        }

        var token = $"guild-token-{Guid.NewGuid()}";
        var tag = $"R{Guid.NewGuid():N}"[..10];
        var entries = new[] { (leader.TacticusUserId, UpstreamRole.LEADER, 10, (long?)null) }
            .Concat(members.Select((member, index) => (member.TacticusUserId, roles[index], 10, (long?)null)))
            .ToArray();
        factory.TacticusApi.ConfigureGuildResponse(
            token, FakeTacticusApi.BuildGuildResponse(Guid.NewGuid(), tag, "Guild", 1, entries));
        factory.TacticusApi.ConfigureGuildRaidSeasons(token, servedSeasons);
        (await leader.Client.PostAsJsonAsync("/api/v1/guild/register", new RegisterGuildRequest(token), Ct))
            .EnsureSuccessStatusCode();
        return new GuildRaidScenario(factory, leader, members, tag, token);
    }

    public Task ConfirmAsync(Account account) => GuildTestHelpers.ConfirmClaimAsync(Leader.Client, account.TacticusUserId);

    public async Task RejectAsync(Account account)
    {
        var member = (await GuildTestHelpers.PlayerOfAsync(Leader.Client, account.TacticusUserId)).Member!;
        (await Leader.Client.PostAsJsonAsync(
            $"/api/v1/guild/members/{member.GuildMemberId}/reject",
            new GuildClaimDecisionRequest(member.Claim!.ProfileClaimId), Ct)).EnsureSuccessStatusCode();
    }

    /// <summary>Has <paramref name="account"/> enter its Tacticus user id again, as after a rejection cleared it.</summary>
    public static async Task RelinkAsync(Account account) =>
        (await account.Client.PutAsJsonAsync("/api/v1/account/tacticus-integration",
            new UpdateTacticusIntegrationRequest(FakeTacticusApi.ValidKey, account.TacticusUserId.ToString()), Ct))
        .EnsureSuccessStatusCode();

    /// <summary>Synchronizes the guild's roster as its Leader, past the sync cooldown.</summary>
    public async Task SyncAsync()
    {
        await GuildTestHelpers.ExpireSyncCooldownAsync(factory);
        (await Leader.Client.PostAsync("/api/v1/guild/sync", null, Ct)).EnsureSuccessStatusCode();
    }

    public static async Task<RegisteredGuildResponse> GuildOfAsync(HttpClient client) =>
        (await (await client.GetAsync("/api/v1/guild", Ct)).Content.ReadFromJsonAsync<MyGuildResponse>(Ct))!.Guild!;

    /// <param name="revision">The settings revision to send; the one the caller reads now when omitted.</param>
    public static async Task<HttpResponseMessage> SetAccessAsync(
        HttpClient client, string? officer, string? member, long? revision = null)
    {
        if (revision is null)
        {
            var settings = await client.GetAsync("/api/v1/guild/raid/settings", Ct);
            revision = settings.IsSuccessStatusCode
                ? (await settings.Content.ReadFromJsonAsync<GuildRaidSettingsResponse>(Ct))!.Revision
                : 0;
        }

        return await client.PutAsJsonAsync("/api/v1/guild/raid-access", new { revision, officer, member }, Ct);
    }

    /// <summary>A season config the catalog has: its encounters decide the hits' bosses and the automatic pick.</summary>
    public const string CatalogConfig = "guild_boss_season_config_1";

    /// <summary>A season config the catalog lacks: the hits alone decide their bosses and the automatic pick.</summary>
    public const string UncataloguedConfig = "config-the-catalog-never-had";

    /// <summary>Stores <paramref name="hits"/> as season <paramref name="season"/> of the guild and records their
    /// players, as the raid refresh does.</summary>
    public async Task SeedSeasonAsync(
        int season, IEnumerable<Hit> hits, bool final = false, string seasonConfigId = CatalogConfig)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlannerDbContext>();
        var hashService = scope.ServiceProvider.GetRequiredService<IColumnHashService>();
        var guildId = await db.Guilds.Where(entity => entity.Tag == Tag).Select(entity => entity.Id).SingleAsync(Ct);
        var stored = new GuildRaidSeason
        {
            Id = GuildRaidSeasonId.From(Guid.CreateVersion7()),
            GuildId = guildId,
            SeasonNumber = season,
            SeasonConfigId = seasonConfigId,
            ObservedAt = DateTimeOffset.UtcNow,
            FinalizedAt = final ? DateTimeOffset.UtcNow : null,
        };
        var completedOn = 1_780_000_000L;
        foreach (var hit in hits)
        {
            var entry = new GuildRaidEntry
            {
                UserId = hit.Player,
                Tier = hit.Tier,
                Set = hit.Set,
                EncounterIndex = hit.EncounterIndex,
                EncounterType = hit.Encounter,
                UnitId = hit.UnitId,
                Rarity = hit.Rarity,
                RemainingHp = hit.RemainingHp,
                MaxHp = 1_000_000,
                DamageDealt = hit.Damage,
                DamageType = hit.DamageType,
                CompletedOn = completedOn++,
                HeroDetails = [.. (hit.Heroes ?? ["titus", "calgar", "tigurius", "eliphas", "ragnar"])
                    .Select(unit => new GuildRaidUnit { UnitId = unit, Power = 100_000 })],
                MachineOfWarDetails = hit.MachineOfWar is { } mow ? new GuildRaidUnit { UnitId = mow, Power = 50_000 } : null,
                GlobalConfigHash = "config",
            };
            Assert.True(GuildRaidEntryNormalizer.TryBuildPastAttack(entry, hashService, out var attack));
            stored.Attacks.Add(attack);
        }

        db.GuildRaidSeasons.Add(stored);
        await db.SaveChangesAsync(Ct);
        await scope.ServiceProvider.GetRequiredService<GuildPlayerRegistry>().AddAsync(
            guildId,
            stored.Attacks.Select(attack => (attack.TacticusUserIdHash, attack.TacticusUserIdSuffix)).Distinct(),
            Ct);
    }

    private static async Task<Account> AccountAsync(PlannerApiFactory factory)
    {
        var (client, tacticusUserId) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);
        return new Account(client, tacticusUserId);
    }
}
