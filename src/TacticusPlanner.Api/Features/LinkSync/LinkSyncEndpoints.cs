using FastEndpoints;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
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
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var response = await ApplyAsync(db, profileId.Value, req, incursion, campaigns, onslaught, now, ct);
                await Send.OkAsync(response, ct);
                return;
            }
            catch (DbUpdateException) when (attempt < Attempts)
            {
                // Another save (a manual edit on another device, or a second sync) landed first: re-read and
                // apply the sections onto the fresh row once.
                db.ChangeTracker.Clear();
            }
            catch (DbUpdateException)
            {
                await this.SendConflictAsync(
                    ApiProblems.Concurrency, "Player data overrides changed during the sync. Try again.", null, ct);
                return;
            }
        }
    }

    private static async Task<LinkSyncResponse> ApplyAsync(
        PlannerDbContext db,
        ProfileId profileId,
        LinkSyncRequest req,
        LinkSyncMapper.IncursionMapping? incursion,
        LinkSyncMapper.CampaignMapping? campaigns,
        IReadOnlyList<OnslaughtProgressOverrideRecord>? onslaught,
        DateTimeOffset now,
        CancellationToken ct)
    {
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
        if (req.Sections.Incursion is { } incursionSection && incursion is not null)
        {
            incursionResult = Decide(state, "incursion", incursionSection.Hash, req.FileWrittenAt)
                ?? Write(state, "incursion", incursionSection.Hash, req.FileWrittenAt, now, incursion.Records.Count, incursion.Skipped, () =>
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
        if (req.Sections.Campaigns is { } campaignsSection && campaigns is not null)
        {
            campaignsResult = Decide(state, "campaigns", campaignsSection.Hash, req.FileWrittenAt)
                ?? Write(state, "campaigns", campaignsSection.Hash, req.FileWrittenAt, now, campaigns.Records.Count, campaigns.Skipped, () =>
                {
                    overrides.BattleProgressOverrides =
                    [
                        .. overrides.BattleProgressOverrides
                            .Where(record => !campaigns.CoveredBattleIds.Contains(record.BattleId)),
                        .. campaigns.Records,
                    ];
                });
        }

        LinkSyncSectionResult? onslaughtResult = null;
        if (req.Sections.Onslaught is { } onslaughtSection && onslaught is not null)
        {
            onslaughtResult = Decide(state, "onslaught", onslaughtSection.Hash, req.FileWrittenAt)
                ?? Write(state, "onslaught", onslaughtSection.Hash, req.FileWrittenAt, now, onslaught.Count, 0, () =>
                {
                    var alliances = onslaught.Select(record => record.Alliance).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    overrides.OnslaughtProgressOverrides =
                    [
                        .. overrides.OnslaughtProgressOverrides.Where(record => !alliances.Contains(record.Alliance)),
                        .. onslaught,
                    ];
                });
        }

        var wroteOverrides = new[] { incursionResult, campaignsResult, onslaughtResult }
            .Any(result => result?.Status == LinkSyncSectionResult.Updated);
        if (wroteOverrides && db.Entry(overrides).State != EntityState.Added)
        {
            // Replacing only JSON-owned collections does not always mark the owner Modified; the revision
            // interceptor works on the owner, so make the write explicit.
            db.Entry(overrides).State = EntityState.Modified;
        }
        else if (!wroteOverrides && db.Entry(overrides).State == EntityState.Added)
        {
            // Nothing to write: do not create an empty overrides row.
            db.Entry(overrides).State = EntityState.Detached;
        }

        state.SyncedAt = now;
        state.Source = req.Source;
        state.LinkVersion = req.LinkVersion;
        if (req.FileWrittenAt > state.FileWrittenAt)
        {
            state.FileWrittenAt = req.FileWrittenAt;
        }

        if (db.Entry(state).State != EntityState.Added)
        {
            db.Entry(state).State = EntityState.Modified;
        }

        await db.SaveChangesAsync(ct);
        return new LinkSyncResponse(
            now,
            overrides.Revision,
            new LinkSyncSectionResults(incursionResult, campaignsResult, onslaughtResult));
    }

    /// <summary>The section's result when it must not be written, or null when it should be.</summary>
    private static LinkSyncSectionResult? Decide(LinkSyncState state, string name, string hash, DateTimeOffset fileWrittenAt)
    {
        var last = state.Sections.FirstOrDefault(section => section.Name == name);
        if (last is null)
        {
            return null;
        }

        if (string.Equals(last.Hash, hash, StringComparison.Ordinal))
        {
            return new(LinkSyncSectionResult.Unchanged, 0, 0);
        }

        return fileWrittenAt < last.FileWrittenAt ? new(LinkSyncSectionResult.OlderThanLastSync, 0, 0) : null;
    }

    private static LinkSyncSectionResult Write(
        LinkSyncState state,
        string name,
        string hash,
        DateTimeOffset fileWrittenAt,
        DateTimeOffset now,
        int written,
        int skipped,
        Action apply)
    {
        apply();
        state.Sections =
        [
            .. state.Sections.Where(section => section.Name != name),
            new LinkSyncSectionRecord { Name = name, Hash = hash, FileWrittenAt = fileWrittenAt, SyncedAt = now },
        ];
        return new(LinkSyncSectionResult.Updated, written, skipped);
    }
}

internal static class LinkSyncEndpointMapping
{
    public static LinkSyncStateResponse ToResponse(LinkSyncState state) => new(
        state.SyncedAt,
        state.Source,
        state.LinkVersion,
        state.FileWrittenAt,
        state.Sections
            .OrderBy(section => section.Name, StringComparer.Ordinal)
            .Select(section => new LinkSyncSectionStateResponse(
                section.Name, section.Hash, section.FileWrittenAt, section.SyncedAt))
            .ToArray());
}

public sealed class LinkSyncValidator : Validator<LinkSyncRequest>
{
    private static readonly string[] Sources = ["link", "upload"];

    public LinkSyncValidator()
    {
        RuleFor(request => request.ContractVersion).Equal(1).WithMessage("Only contract version 1 is supported.");
        RuleFor(request => request.Source).Must(source => Sources.Contains(source))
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
