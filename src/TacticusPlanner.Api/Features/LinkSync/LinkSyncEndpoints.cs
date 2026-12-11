using FastEndpoints;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Http;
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
                + "Onslaught position of each alliance in the section. A section whose hash matches the last sync, "
                + "or that comes from an older file, writes nothing.";
            summary.Response<LinkSyncResponse>(StatusCodes.Status200OK, "What each section did.");
            summary.Response(StatusCodes.Status409Conflict, "The overrides kept changing during the sync; send it again.");
        });
    }

    public override async Task HandleAsync(LinkSyncRequest req, CancellationToken ct)
    {
        var profileId = ProcessorState<CurrentUserState>().ProfileId;
        if (profileId is null)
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
            req, LinkSyncSources.Parse(req.Source), fileWrittenAt, catalog.Version, now, incursion, campaigns, onslaught);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var response = await ApplyAsync(db, profileId.Value, write, ct);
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
            TableName: "player_data_overrides" or "link_sync_states",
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
        IReadOnlyList<OnslaughtProgressOverrideRecord>? Onslaught);

    private static async Task<LinkSyncResponse> ApplyAsync(
        PlannerDbContext db,
        ProfileId profileId,
        SyncWrite write,
        CancellationToken ct)
    {
        var req = write.Request;
        var overrides = await db.PlayerDataOverrides.FirstOrDefaultAsync(entity => entity.Id == profileId, ct);
        if (overrides is null)
        {
            overrides = new PlayerDataOverride { Id = profileId };
            db.PlayerDataOverrides.Add(overrides);
        }

        var state = await db.LinkSyncStates.FirstOrDefaultAsync(entity => entity.Id == profileId, ct);
        if (state is null)
        {
            state = new LinkSyncState { Id = profileId };
            db.LinkSyncStates.Add(state);
        }

        LinkSyncSectionResult? incursionResult = null;
        if (req.Sections.Incursion is { } incursionSection && write.Incursion is { } incursion)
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
        if (req.Sections.Campaigns is { } campaignsSection && write.Campaigns is { } campaigns)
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
        if (req.Sections.Onslaught is { } onslaughtSection && write.Onslaught is { } onslaught)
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

        var wrote = new[] { incursionResult, campaignsResult, onslaughtResult }
            .Any(result => result?.Status == LinkSyncSectionResult.Updated);
        if (wrote)
        {
            // Replacing only JSON-owned collections does not always mark the owner Modified; the revision
            // interceptor works on the owner, so make both writes explicit.
            if (db.Entry(overrides).State != EntityState.Added)
            {
                db.Entry(overrides).State = EntityState.Modified;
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

        return new LinkSyncResponse(
            write.Now,
            overrides.Revision,
            new LinkSyncSectionResults(incursionResult, campaignsResult, onslaughtResult));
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

        apply();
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
        return new(LinkSyncSectionResult.Updated, written, skipped);
    }
}

/// <summary>The wire names of <see cref="LinkSyncSource"/> and <see cref="LinkSyncSection"/>: lowercase.</summary>
internal static class LinkSyncSources
{
    public static readonly string[] WireNames = [.. Enum.GetValues<LinkSyncSource>().Select(ToWire)];

    public static string ToWire(LinkSyncSource source) => source.ToString().ToLowerInvariant();

    public static string ToWire(LinkSyncSection section) => section.ToString().ToLowerInvariant();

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
    }

    private static bool Unique<T>(IEnumerable<T> values)
    {
        var list = values.Where(value => value is not null).ToList();
        return list.Distinct().Count() == list.Count;
    }
}
