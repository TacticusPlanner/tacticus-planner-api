using FastEndpoints;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Features.GuildWars;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Domain.GuildWars;
using TacticusPlanner.Domain.PlayerData;
using TacticusPlanner.Domain.Profiles;
using TacticusPlanner.GameCatalog;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.LinkSync;

public sealed class GetLinkSyncEndpoint : EndpointWithoutRequest<LinkSyncStateResponse>
{
    public override void Configure()
    {
        Get("link/sync");
        Summary(summary =>
        {
            summary.Summary = "Gets the current profile's last Tacticus Planner Link sync.";
            summary.Response<LinkSyncStateResponse>(StatusCodes.Status200OK, "The last sync and the sections it wrote.");
            summary.Response(StatusCodes.Status204NoContent, "The profile never synced.");
        });
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var profileId = ProcessorState<CurrentUserState>().ProfileId;
        if (profileId is null)
        {
            await this.SendNotFoundProblemAsync(ct);
            return;
        }

        var profileIdValue = profileId.Value;
        var state = await Resolve<PlannerDbContext>().LinkSyncStates.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == profileIdValue, ct);
        if (state is null)
        {
            await Send.NoContentAsync(ct);
            return;
        }

        await Send.OkAsync(LinkSyncEndpointMapping.ToResponse(state), ct);
    }
}

public sealed class LinkSyncEndpoint : Endpoint<LinkSyncRequest, LinkSyncResponse>
{
    private const int Attempts = 2;

    public override void Configure()
    {
        Post("link/sync");
        Summary(summary =>
        {
            summary.Summary = "Writes the parsed sections of the player's game file into the manual overrides.";
            summary.Description = "For each section sent, replaces the override records it covers: Incursion stars "
                + "of each MoW in the section, battle progress of the regular campaigns in the section, and the "
                + "Onslaught position of each alliance in the section. A guildWar section finds or starts the game's "
                + "war, keeps the file's tokens and used units on it and upserts the attacks it shows. A section "
                + "whose hash matches the last sync, or that comes from an older file, writes nothing.";
            summary.Response<LinkSyncResponse>(StatusCodes.Status200OK, "What each section did.");
            summary.Response(StatusCodes.Status409Conflict, "The overrides kept changing during the sync; send it again.");
        });
    }

    public override async Task HandleAsync(LinkSyncRequest req, CancellationToken ct)
    {
        if (ProcessorState<CurrentUserState>().ProfileId is not { } profileId)
        {
            await this.SendNotFoundProblemAsync(ct);
            return;
        }

        var catalog = Resolve<IGameCatalogProvider>().Current;
        var incursion = req.Sections.Incursion is { } incursionSection
            ? LinkSyncMapper.MapIncursion(incursionSection, catalog)
            : null;
        var campaigns = req.Sections.Campaigns is { } campaignsSection
            ? LinkSyncMapper.MapCampaigns(campaignsSection, catalog)
            : null;
        var onslaught = req.Sections.Onslaught is { } onslaughtSection
            ? LinkSyncMapper.MapOnslaught(onslaughtSection)
            : null;

        var db = Resolve<PlannerDbContext>();
        var now = Resolve<TimeProvider>().GetUtcNow();
        // A file stamped in the future (a wrong PC clock, a copied file) would make every real file look older
        // and block its sections for good: count it as written now.
        var fileWrittenAt = req.FileWrittenAt > now ? now : req.FileWrittenAt;
        var write = new SyncWrite(
            req, LinkSyncSources.Parse(req.Source), fileWrittenAt, catalog.Version, now, incursion, campaigns, onslaught,
            GuildWarCatalogFacts.For(catalog));
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                // War writes hold the profile lock, like every Guild War endpoint, so the one-current-war index and the
                // attacks hold under concurrency.
                var response = req.Sections.GuildWar is null
                    ? await ApplyAsync(db, profileId, write, ct)
                    : await db.ExecuteProfileLockedAsync(async transaction =>
                    {
                        var locked = await ApplyAsync(db, profileId, write, ct);
                        await transaction.CommitAsync(ct);
                        return locked;
                    }, ct);
                await Send.OkAsync(response, ct);
                return;
            }
            catch (DbUpdateException exception) when (IsConcurrentWrite(exception) && attempt < Attempts)
            {
                // Another save (a manual edit on another device, or a second sync) landed first: re-read and
                // apply the sections onto the fresh rows once.
                db.ChangeTracker.Clear();
            }
            catch (DbUpdateException exception) when (IsConcurrentWrite(exception))
            {
                await this.SendConflictAsync(
                    ApiProblems.Concurrency, "Player data overrides changed during the sync. Try again.", null, ct);
                return;
            }
        }
    }

    /// <summary>
    /// A stale revision on the overrides or sync-state row, or another request creating one of them first. Any
    /// other database error is not a race and surfaces as is.
    /// </summary>
    private static bool IsConcurrentWrite(DbUpdateException exception) =>
        exception is DbUpdateConcurrencyException
        || exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            TableName: "player_data_overrides" or "link_sync_states" or "guild_wars" or "guild_war_attacks",
        };

    /// <summary>Everything one sync writes, mapped once before the attempts.</summary>
    private sealed record SyncWrite(
        LinkSyncRequest Request,
        LinkSyncSource Source,
        DateTimeOffset FileWrittenAt,
        string CatalogVersion,
        DateTimeOffset Now,
        LinkSyncMapper.IncursionMapping? Incursion,
        LinkSyncMapper.CampaignMapping? Campaigns,
        IReadOnlyList<OnslaughtProgressOverrideRecord>? Onslaught,
        GuildWarRuleFacts GuildWarFacts);

    private static async Task<LinkSyncResponse> ApplyAsync(
        PlannerDbContext db,
        ProfileId profileId,
        SyncWrite write,
        CancellationToken ct)
    {
        var req = write.Request;
        // Added to the context only once the war is written: the war's own saves must not write it half-filled.
        var state = await db.LinkSyncStates.FirstOrDefaultAsync(entity => entity.Id == profileId, ct);
        var stateIsNew = state is null;
        state ??= new LinkSyncState { Id = profileId };

        LinkSyncSectionResult? guildWarResult = null;
        var guildWarWrote = false;
        if (req.Sections.GuildWar is { } guildWarSection)
        {
            guildWarResult = Gate(state, write, LinkSyncSection.GuildWar, guildWarSection.Hash);
            if (guildWarResult is null)
            {
                var outcome = await LinkGuildWarSync.ApplyAsync(
                    db, profileId, guildWarSection, write.GuildWarFacts, write.Now, write.FileWrittenAt, ct);
                if (outcome.Wrote)
                {
                    Record(state, write, LinkSyncSection.GuildWar, guildWarSection.Hash);
                    guildWarWrote = true;
                }

                // A war the catalog can't hold is reported as skipped and not recorded, so a later sync tries again.
                guildWarResult = new(LinkSyncSectionResult.Updated, outcome.Written, outcome.Skipped);
            }
        }

        if (stateIsNew)
            db.LinkSyncStates.Add(state);

        // Loaded (or created) only for a section that writes into the overrides: a war-only sync leaves them alone.
        PlayerDataOverride? overrides = null;
        if (req.Sections.Incursion is not null || req.Sections.Campaigns is not null || req.Sections.Onslaught is not null)
        {
            overrides = await db.PlayerDataOverrides.FirstOrDefaultAsync(entity => entity.Id == profileId, ct);
            if (overrides is null)
            {
                overrides = new PlayerDataOverride { Id = profileId };
                db.PlayerDataOverrides.Add(overrides);
            }
        }

        LinkSyncSectionResult? incursionResult = null;
        if (overrides is not null && req.Sections.Incursion is { } incursionSection && write.Incursion is { } incursion)
        {
            incursionResult = Sync(state, write, LinkSyncSection.Incursion, incursionSection.Hash, incursion.Records.Count, incursion.Skipped, () =>
            {
                overrides.IncursionBattleProgressOverrides =
                [
                    .. (overrides.IncursionBattleProgressOverrides ?? [])
                        .Where(record => !incursion.CoveredMowIds.Contains(record.MowId)),
                    .. incursion.Records,
                ];
            });
        }

        LinkSyncSectionResult? campaignsResult = null;
        if (overrides is not null && req.Sections.Campaigns is { } campaignsSection && write.Campaigns is { } campaigns)
        {
            campaignsResult = Sync(state, write, LinkSyncSection.Campaigns, campaignsSection.Hash, campaigns.Records.Count, campaigns.Skipped, () =>
            {
                // Rows saved before the column existed hold NULL.
                overrides.BattleProgressOverrides =
                [
                    .. (overrides.BattleProgressOverrides ?? [])
                        .Where(record => !campaigns.CoveredBattleIds.Contains(record.BattleId)),
                    .. campaigns.Records,
                ];
            });
        }

        LinkSyncSectionResult? onslaughtResult = null;
        if (overrides is not null && req.Sections.Onslaught is { } onslaughtSection && write.Onslaught is { } onslaught)
        {
            onslaughtResult = Sync(state, write, LinkSyncSection.Onslaught, onslaughtSection.Hash, onslaught.Count, 0, () =>
            {
                var alliances = onslaught.Select(record => record.Alliance).ToHashSet(StringComparer.OrdinalIgnoreCase);
                overrides.OnslaughtProgressOverrides =
                [
                    .. (overrides.OnslaughtProgressOverrides ?? []).Where(record => !alliances.Contains(record.Alliance)),
                    .. onslaught,
                ];
            });
        }

        var overridesWrote = new[] { incursionResult, campaignsResult, onslaughtResult }
            .Any(result => result?.Status == LinkSyncSectionResult.Updated);
        var wrote = overridesWrote || guildWarWrote;
        if (wrote)
        {
            // Replacing only JSON-owned collections does not always mark the owner Modified; the revision
            // interceptor works on the owner, so make both writes explicit. A sync that only wrote the war leaves
            // the overrides (and their revision) alone.
            if (overrides is not null)
            {
                if (!overridesWrote)
                {
                    if (db.Entry(overrides).State == EntityState.Added)
                        db.Entry(overrides).State = EntityState.Detached;
                }
                else if (db.Entry(overrides).State != EntityState.Added)
                {
                    db.Entry(overrides).State = EntityState.Modified;
                }
            }

            state.SyncedAt = write.Now;
            state.Source = write.Source;
            state.LinkVersion = req.LinkVersion;
            if (write.FileWrittenAt > state.FileWrittenAt)
            {
                state.FileWrittenAt = write.FileWrittenAt;
            }

            if (db.Entry(state).State != EntityState.Added)
            {
                db.Entry(state).State = EntityState.Modified;
            }

            await db.SaveChangesAsync(ct);
        }
        else
        {
            // Nothing new: keep both rows as they are (GET keeps describing the last sync that wrote something).
            db.ChangeTracker.Clear();
        }

        var revision = overrides is not null && db.Entry(overrides).State != EntityState.Detached
            ? overrides.Revision
            : await db.PlayerDataOverrides.Where(entity => entity.Id == profileId)
                .Select(entity => entity.Revision).FirstOrDefaultAsync(ct);
        return new LinkSyncResponse(
            write.Now,
            revision,
            new LinkSyncSectionResults(incursionResult, campaignsResult, onslaughtResult, guildWarResult));
    }

    /// <summary>
    /// Writes one section unless its hash matches the last write under the same catalog version, or the file is
    /// older than the one that last wrote it.
    /// </summary>
    private static LinkSyncSectionResult Sync(
        LinkSyncState state,
        SyncWrite write,
        LinkSyncSection name,
        string hash,
        int written,
        int skipped,
        Action apply)
    {
        if (Gate(state, write, name, hash) is { } skip)
        {
            return skip;
        }

        apply();
        Record(state, write, name, hash);
        return new(LinkSyncSectionResult.Updated, written, skipped);
    }

    /// <summary>Unchanged or older-file result when the section must not be written, else null.</summary>
    private static LinkSyncSectionResult? Gate(LinkSyncState state, SyncWrite write, LinkSyncSection name, string hash)
    {
        var last = state.Sections.FirstOrDefault(section => section.Name == name);
        if (last is not null
            && string.Equals(last.Hash, hash, StringComparison.Ordinal)
            && string.Equals(last.CatalogVersion, write.CatalogVersion, StringComparison.Ordinal))
        {
            return new(LinkSyncSectionResult.Unchanged, 0, 0);
        }

        if (last is not null && write.FileWrittenAt < last.FileWrittenAt)
        {
            return new(LinkSyncSectionResult.OlderThanLastSync, 0, 0);
        }

        return null;
    }

    /// <summary>Records the section's last write.</summary>
    private static void Record(LinkSyncState state, SyncWrite write, LinkSyncSection name, string hash)
    {
        state.Sections =
        [
            .. state.Sections.Where(section => section.Name != name),
            new LinkSyncSectionRecord
            {
                Name = name,
                Hash = hash,
                CatalogVersion = write.CatalogVersion,
                FileWrittenAt = write.FileWrittenAt,
                SyncedAt = write.Now,
            },
        ];
    }
}

/// <summary>The wire names of <see cref="LinkSyncSource"/> (lowercase) and <see cref="LinkSyncSection"/> (camelCase).</summary>
internal static class LinkSyncSources
{
    public static readonly string[] WireNames = [.. Enum.GetValues<LinkSyncSource>().Select(ToWire)];

    public static string ToWire(LinkSyncSource source) => source.ToString().ToLowerInvariant();

    /// <summary>camelCase, like the request's section names (<c>guildWar</c>).</summary>
    public static string ToWire(LinkSyncSection section)
    {
        var name = section.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }

    public static LinkSyncSource Parse(string wire) =>
        Enum.GetValues<LinkSyncSource>().First(source => string.Equals(ToWire(source), wire, StringComparison.Ordinal));
}

internal static class LinkSyncEndpointMapping
{
    public static LinkSyncStateResponse ToResponse(LinkSyncState state) => new(
        state.SyncedAt,
        LinkSyncSources.ToWire(state.Source),
        state.LinkVersion,
        state.FileWrittenAt,
        state.Sections
            .Select(section => new LinkSyncSectionStateResponse(
                LinkSyncSources.ToWire(section.Name), section.Hash, section.FileWrittenAt, section.SyncedAt))
            .OrderBy(section => section.Name, StringComparer.Ordinal)
            .ToArray());
}

public sealed class LinkSyncValidator : Validator<LinkSyncRequest>
{
    public LinkSyncValidator()
    {
        RuleFor(request => request.ContractVersion).Equal(1).WithMessage("Only contract version 1 is supported.");
        RuleFor(request => request.FileWrittenAt).NotEqual(default(DateTimeOffset))
            .WithMessage("FileWrittenAt is required.");
        RuleFor(request => request.Source).Must(source => LinkSyncSources.WireNames.Contains(source))
            .WithMessage("Source must be 'link' or 'upload'.");
        RuleFor(request => request.LinkVersion).MaximumLength(32);
        RuleFor(request => request.Sections).NotNull();

        RuleFor(request => request.Sections.Incursion!).ChildRules(section =>
        {
            section.RuleFor(value => value.Hash).NotEmpty().MaximumLength(128);
            section.RuleFor(value => value.Mows).NotNull();
            section.RuleFor(value => value.Mows).Must(mows => Unique(mows.Select(mow => mow?.MowId)))
                .When(value => value.Mows is not null).WithMessage("Each MoW may appear only once.");
            section.RuleForEach(value => value.Mows).NotNull().ChildRules(mow =>
            {
                mow.RuleFor(value => value.MowId).NotEmpty();
                mow.RuleFor(value => value.Tiers).NotNull();
                mow.RuleFor(value => value.Tiers).Must(tiers => Unique(tiers.Select(tier => tier?.TierIndex)))
                    .When(value => value.Tiers is not null).WithMessage("Each tier may appear only once.");
                mow.RuleForEach(value => value.Tiers).NotNull().ChildRules(tier =>
                {
                    tier.RuleFor(value => value.TierIndex).GreaterThanOrEqualTo(0);
                    tier.RuleFor(value => value.Levels).NotNull();
                    tier.RuleFor(value => value.Levels).Must(levels => Unique(levels.Select(level => level?.NodeIndex)))
                        .When(value => value.Levels is not null).WithMessage("Each node may appear only once.");
                    tier.RuleForEach(value => value.Levels).NotNull().ChildRules(level =>
                    {
                        level.RuleFor(value => value.NodeIndex).GreaterThanOrEqualTo(0);
                        level.RuleFor(value => value.Stars).InclusiveBetween(1, 3);
                    });
                });
            });
        }).When(request => request.Sections?.Incursion is not null);

        RuleFor(request => request.Sections.Campaigns!).ChildRules(section =>
        {
            section.RuleFor(value => value.Hash).NotEmpty().MaximumLength(128);
            section.RuleFor(value => value.Groups).NotNull();
            section.RuleFor(value => value.Groups).Must(groups => Unique(groups.Select(group => group?.GroupId)))
                .When(value => value.Groups is not null).WithMessage("Each campaign may appear only once.");
            section.RuleForEach(value => value.Groups).NotNull().ChildRules(group =>
            {
                group.RuleFor(value => value.GroupId).NotEmpty();
                group.RuleFor(value => value.Battles).NotNull();
                group.RuleFor(value => value.Battles).Must(battles => Unique(battles.Select(battle => battle?.BattleIndex)))
                    .When(value => value.Battles is not null).WithMessage("Each battle may appear only once.");
                group.RuleForEach(value => value.Battles).NotNull().ChildRules(battle =>
                {
                    battle.RuleFor(value => value.BattleIndex).GreaterThanOrEqualTo(0);
                    battle.RuleFor(value => value.Stars).InclusiveBetween(1, 3);
                });
            });
        }).When(request => request.Sections?.Campaigns is not null);

        RuleFor(request => request.Sections.Onslaught!).ChildRules(section =>
        {
            section.RuleFor(value => value.Hash).NotEmpty().MaximumLength(128);
            section.RuleFor(value => value.Alliances).NotNull();
            section.RuleFor(value => value.Alliances)
                .Must(alliances => Unique(alliances.Select(alliance => alliance?.Alliance?.ToUpperInvariant())))
                .When(value => value.Alliances is not null).WithMessage("Each alliance may appear only once.");
            section.RuleForEach(value => value.Alliances).NotNull().ChildRules(alliance =>
            {
                alliance.RuleFor(value => value.Alliance)
                    .Must(name => LinkSyncMapper.Alliances.Any(known =>
                        string.Equals(known, name, StringComparison.OrdinalIgnoreCase)))
                    .WithMessage("Alliance must be Imperial, Xenos or Chaos.");
                alliance.RuleFor(value => value.HighestUnlockedTier).InclusiveBetween(1, LinkSyncMapper.OnslaughtMaxTier);
            });
        }).When(request => request.Sections?.Onslaught is not null);

        RuleFor(request => request.Sections.GuildWar!).ChildRules(section =>
        {
            section.RuleFor(value => value.Hash).NotEmpty().MaximumLength(128);
            section.RuleFor(value => value.GameWarId).NotEmpty().MaximumLength(GuildWarValidation.MaxIdLength);
            section.RuleFor(value => value.SeasonId).NotEmpty().MaximumLength(GuildWarValidation.MaxIdLength);
            section.RuleFor(value => value.StartsOn).NotEqual(default(DateTimeOffset));
            section.RuleFor(value => value.EndsOn).GreaterThan(value => value.StartsOn);
            // The upper bound is the season's own levels: a level the catalog lacks skips the war, not the whole sync.
            section.RuleFor(value => value.BattlefieldLevel).GreaterThanOrEqualTo(0);
            section.RuleFor(value => value.TokensLeft).InclusiveBetween(0, MaxTokens);
            section.RuleFor(value => value.UsedUnitIds).NotNull();
            section.RuleFor(value => value.UsedUnitIds).Must(ids => ids.Count <= MaxUsedUnits && Unique(ids))
                .When(value => value.UsedUnitIds is not null)
                .WithMessage($"UsedUnitIds must be unique and at most {MaxUsedUnits}.");
            section.RuleForEach(value => value.UsedUnitIds).NotEmpty().MaximumLength(GuildWarValidation.MaxIdLength);
            section.RuleFor(value => value.Attacks).NotNull();
            section.RuleFor(value => value.Attacks)
                .Must(attacks => attacks.Count <= MaxAttacks && Unique(attacks.Select(attack => attack?.Key)))
                .When(value => value.Attacks is not null)
                .WithMessage($"Each attack key may appear only once, and at most {MaxAttacks} attacks.");
            section.RuleForEach(value => value.Attacks).NotNull().ChildRules(attack =>
            {
                attack.RuleFor(value => value.Key).NotEmpty().MaximumLength(GuildWarValidation.MaxIdLength);
                attack.RuleFor(value => value.Result)
                    .Must(result => result is LinkGuildWarSync.Won or LinkGuildWarSync.Lost)
                    .WithMessage("Result must be 'won' or 'lost'.");
                attack.RuleFor(value => value.ZoneId).NotEmpty().MaximumLength(GuildWarValidation.MaxIdLength);
                attack.RuleFor(value => value.Row).InclusiveBetween(0, GuildWarValidation.GridRows - 1);
                attack.RuleFor(value => value.Column).InclusiveBetween(0, GuildWarValidation.GridColumns - 1);
                attack.RuleFor(value => value.Slot).InclusiveBetween(0, GuildWarValidation.Slots - 1);
                attack.RuleFor(value => value.Characters!)
                    .Must(units => units.Count is >= 1 and <= GuildWarValidation.MaxLineupCharacters
                        && Unique(units.Select(unit => unit?.UnitId)))
                    .When(value => value.Characters is not null)
                    .WithMessage("A lineup has 1 to 5 distinct characters.");
                attack.RuleForEach(value => value.Characters).NotNull().SetValidator(new UnitValidator(rank: true))
                    .When(value => value.Characters is not null);
                attack.RuleFor(value => value.Mow!).SetValidator(new UnitValidator(rank: false))
                    .When(value => value.Mow is not null);
                attack.RuleFor(value => value.Mow).Null().When(value => value.Characters is null)
                    .WithMessage("A MoW is sent only with the lineup's characters.");
                attack.RuleFor(value => value.LostUnitIds).Null().When(value => value.Characters is null)
                    .WithMessage("Lost units are sent only with the lineup.");
                attack.RuleFor(value => value.LostUnitIds!)
                    .Must(ids => ids.Count <= GuildWarValidation.MaxLineupCharacters + 1 && Unique(ids))
                    .When(value => value.LostUnitIds is not null)
                    .WithMessage("Lost units must be distinct lineup units.");
                attack.RuleFor(value => value.Enemy).NotNull();
                attack.RuleFor(value => value.Enemy).ChildRules(enemy =>
                {
                    enemy.RuleFor(value => value.Characters).NotNull();
                    enemy.RuleFor(value => value.Characters)
                        .Must(units => units.Count <= GuildWarValidation.MaxEnemyCharacters
                            && Unique(units.Select(unit => unit?.UnitId)))
                        .When(value => value.Characters is not null)
                        .WithMessage("The enemy has at most 5 distinct characters.");
                    enemy.RuleForEach(value => value.Characters).NotNull()
                        .SetValidator(new EnemyUnitValidator(rank: true));
                    enemy.RuleFor(value => value.Mow!).SetValidator(new EnemyUnitValidator(rank: false))
                        .When(value => value.Mow is not null);
                    enemy.RuleFor(value => value.Buffs).NotNull();
                    enemy.RuleFor(value => value.Buffs)
                        .Must(buffs => buffs.Count <= GuildWarValidation.MaxBuffIds
                            && Unique(buffs.Select(buff => buff?.Id)))
                        .When(value => value.Buffs is not null)
                        .WithMessage("Each buff may appear only once.");
                    enemy.RuleForEach(value => value.Buffs).NotNull().ChildRules(buff =>
                    {
                        buff.RuleFor(value => value.Id).NotEmpty().MaximumLength(GuildWarValidation.MaxIdLength);
                        buff.RuleFor(value => value.Count).InclusiveBetween(1, GuildWarValidation.MaxBuffCount);
                    });
                    enemy.RuleFor(value => value.BoardId).MaximumLength(GuildWarValidation.MaxIdLength);
                }).When(value => value.Enemy is not null);
            });
        }).When(request => request.Sections?.GuildWar is not null);
    }

    private const int MaxTokens = 100;
    private const int MaxUsedUnits = 200;
    private const int MaxAttacks = 100;
    private const int MaxProgressionIndex = 19;
    private const int MaxRank = 20;

    /// <summary>A unit of the player's lineup: a known progression index and a rank for a character, none for a MoW.</summary>
    private sealed class UnitValidator : AbstractValidator<LinkGuildWarUnit>
    {
        public UnitValidator(bool rank)
        {
            RuleFor(unit => unit.UnitId).NotEmpty().MaximumLength(GuildWarValidation.MaxIdLength);
            RuleFor(unit => unit.ProgressionIndex).InclusiveBetween(0, MaxProgressionIndex);
            if (rank)
                RuleFor(unit => unit.Rank).NotNull().InclusiveBetween(0, MaxRank);
            else
                RuleFor(unit => unit.Rank).Null();
        }
    }

    private sealed class EnemyUnitValidator : AbstractValidator<LinkGuildWarEnemyUnit>
    {
        public EnemyUnitValidator(bool rank)
        {
            RuleFor(unit => unit.UnitId).NotEmpty().MaximumLength(GuildWarValidation.MaxIdLength);
            RuleFor(unit => unit.ProgressionIndex).InclusiveBetween(0, MaxProgressionIndex);
            if (rank)
                RuleFor(unit => unit.Rank).NotNull().InclusiveBetween(0, MaxRank);
            else
                RuleFor(unit => unit.Rank).Null();
            RuleFor(unit => unit.HealthMax).InclusiveBetween(1, GuildWarValidation.MaxHealth);
        }
    }

    private static bool Unique<T>(IEnumerable<T> values)
    {
        var list = values.Where(value => value is not null).ToList();
        return list.Distinct().Count() == list.Count;
    }
}
