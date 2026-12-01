using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Features.FeatureFlags;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.GameCatalog;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Guilds;

/// <param name="Text">The guild's modifier; <see langword="null"/> when none is stored.</param>
public sealed record GuildRaidEncounterModifier(
    GuildRaidDifficulty Difficulty,
    int Set,
    int EncounterIndex,
    GuildRaidEncounterType EncounterType,
    string UnitSetId,
    string? Text);

/// <param name="Encounters">Every encounter of the season's Legendary and Mythic sets, in fight order.</param>
public sealed record GuildRaidModifiersResponse(int Season, IReadOnlyList<GuildRaidEncounterModifier> Encounters);

/// <summary>The season's encounters from its catalog configuration, with the guild's stored texts.</summary>
internal static class GuildRaidModifiersView
{
    public static async Task<GuildRaidModifiersResponse> ResponseAsync(
        PlannerDbContext db, IGameCatalogProvider catalog, GuildRaidSeason season, CancellationToken ct)
    {
        var texts = (await db.GuildRaidModifiers.AsNoTracking()
                .Where(entity => entity.GuildId == season.GuildId && entity.SeasonNumber == season.SeasonNumber)
                .ToListAsync(ct))
            .ToDictionary(entity => (entity.Difficulty, entity.Set, entity.EncounterIndex), entity => entity.Text);
        return new GuildRaidModifiersResponse(
            season.SeasonNumber,
            [.. EncountersOf(catalog, season).Select(encounter => new GuildRaidEncounterModifier(
                encounter.Difficulty,
                encounter.Set,
                encounter.EncounterIndex,
                encounter.EncounterType,
                encounter.UnitSetId,
                texts.GetValueOrDefault((encounter.Difficulty, encounter.Set, encounter.EncounterIndex))))]);
    }

    public static IReadOnlyList<GuildRaidEncounterPosition> EncountersOf(IGameCatalogProvider catalog, GuildRaidSeason season) =>
        GuildRaidEncounters.LegendaryAndMythic(catalog.Current.RaidBossesView.Seasons.GetValueOrDefault(season.SeasonConfigId));
}

public sealed class GetGuildRaidModifiersEndpoint : EndpointWithoutRequest<GuildRaidModifiersResponse>
{
    public override void Configure()
    {
        Get("guild/raid/seasons/{season}/modifiers");
        this.RequireFeature(FeatureFlags.FeatureFlags.GuildRaidPerformance);
        Summary(summary =>
        {
            summary.Summary = "Lists a stored raid season's Legendary and Mythic encounters with the guild's modifiers.";
            summary.Description = "In fight order: difficulty, then set, then encounter index. Ids only; names and "
                + "portraits are the client's. A season whose configuration the catalog lacks lists no encounters. For "
                + "any caller whose raid access is not None. Never calls the Tacticus API.";
            summary.Response<GuildRaidModifiersResponse>(StatusCodes.Status200OK, "The season's encounters and texts.");
            summary.Response(StatusCodes.Status400BadRequest, "The season is not a number or latest.");
            summary.Response(StatusCodes.Status401Unauthorized, "The request is missing required identity claims.");
            summary.Response(StatusCodes.Status403Forbidden, "guildRaidAccessDenied: None.");
            summary.Response(StatusCodes.Status404NotFound,
                "The profile is not provisioned, or guildRaidSeasonNotFound: the guild stored no such season.");
            summary.Response(StatusCodes.Status409Conflict, "guildNotLinked: no registered guild is linked to the caller.");
        });
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        if (!GuildRaidFilterQuery.TryParseSeason(HttpContext.GetRouteValue("season")?.ToString(), out var seasonNumber))
        {
            AddError(GuildRaidFilterQuery.MalformedSeasonMessage);
            await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
            return;
        }

        var db = Resolve<PlannerDbContext>();
        if (await GuildRaidReadAccess.ResolveAsync(
                this, db, ProcessorState<CurrentUserState>().ProfileId, seasonNumber,
                access => access != GuildRaidAccess.None, latestWithHits: false, ct) is not { } context)
        {
            return;
        }

        await Send.OkAsync(await GuildRaidModifiersView.ResponseAsync(db, Resolve<IGameCatalogProvider>(), context.Season, ct), ct);
    }
}

/// <param name="Difficulty">Legendary or Mythic; required.</param>
/// <param name="Set">Required.</param>
/// <param name="EncounterIndex">Required.</param>
/// <param name="Text">At most 60 characters once trimmed, without control characters; blank or null clears it.</param>
public sealed record GuildRaidModifierChange(GuildRaidDifficulty? Difficulty, int? Set, int? EncounterIndex, string? Text);

/// <param name="Modifiers">The encounters to change, at least one; every other encounter keeps its text.</param>
public sealed record SetGuildRaidModifiersRequest(List<GuildRaidModifierChange>? Modifiers);

public sealed class SetGuildRaidModifiersEndpoint : Endpoint<SetGuildRaidModifiersRequest, GuildRaidModifiersResponse>
{
    public override void Configure()
    {
        Put("guild/raid/seasons/{season}/modifiers");
        this.RequireFeature(FeatureFlags.FeatureFlags.GuildRaidPerformance);
        Summary(summary =>
        {
            summary.Summary = "Sets the guild's modifiers on the listed encounters of a stored raid season.";
            summary.Description = "For a confirmed Leader or Co-Leader. Changes only the encounters listed, so two "
                + "leaders editing different encounters never overwrite each other; on the same encounter the later save "
                + "wins. A text is trimmed, and a blank one clears the encounter. Never calls the Tacticus API.";
            summary.Response<GuildRaidModifiersResponse>(StatusCodes.Status200OK, "The season's encounters and texts.");
            summary.Response(StatusCodes.Status400BadRequest,
                "The list is empty, or an item names no Legendary or Mythic encounter of the season, names one twice, "
                + "or has a text over 60 characters or with control characters.");
            summary.Response(StatusCodes.Status401Unauthorized, "The request is missing required identity claims.");
            summary.Response(StatusCodes.Status403Forbidden,
                "guildVerificationRequired: the caller is not a confirmed Leader or Co-Leader.");
            summary.Response(StatusCodes.Status404NotFound,
                "The profile is not provisioned, or guildRaidSeasonNotFound: the guild stored no such season.");
            summary.Response(StatusCodes.Status409Conflict, "guildNotLinked: no registered guild is linked to the caller.");
        });
    }

    public override async Task HandleAsync(SetGuildRaidModifiersRequest req, CancellationToken ct)
    {
        var validSeason = GuildRaidFilterQuery.TryParseSeason(HttpContext.GetRouteValue("season")?.ToString(), out var seasonNumber);
        if (!validSeason)
        {
            AddError(GuildRaidFilterQuery.MalformedSeasonMessage);
        }

        var changes = Validate(req.Modifiers);
        if (ValidationFailed)
        {
            await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
            return;
        }

        var db = Resolve<PlannerDbContext>();
        if (await GuildManagerAccess.ResolveAsync(this, db, ProcessorState<CurrentUserState>().ProfileId, ct) is not { } access)
        {
            return;
        }

        var seasons = db.GuildRaidSeasons.AsNoTracking().Where(entity => entity.GuildId == access.Guild.Id);
        var season = seasonNumber is { } number
            ? await seasons.SingleOrDefaultAsync(entity => entity.SeasonNumber == number, ct)
            : await seasons.OrderByDescending(entity => entity.SeasonNumber).FirstOrDefaultAsync(ct);
        if (season is null)
        {
            await this.SendProblemAsync(
                StatusCodes.Status404NotFound, ct, "The guild has no stored hits for this season.",
                GuildRaidReadAccess.SeasonNotFoundIssueCode);
            return;
        }

        var catalog = Resolve<IGameCatalogProvider>();
        var encounters = GuildRaidModifiersView.EncountersOf(catalog, season)
            .Select(encounter => new EncounterKey(encounter.Difficulty, encounter.Set, encounter.EncounterIndex))
            .ToHashSet();
        if (changes.Any(change => !encounters.Contains(change.Key)))
        {
            AddError(request => request.Modifiers!, "Each item must name a Legendary or Mythic encounter of the season.");
            await Send.ErrorsAsync(StatusCodes.Status400BadRequest, ct);
            return;
        }

        await MergeAsync(db, season, changes, Resolve<TimeProvider>().GetUtcNow(), ct);
        await Send.OkAsync(await GuildRaidModifiersView.ResponseAsync(db, catalog, season, ct), ct);
    }

    /// <summary>Upserts the listed texts and deletes the cleared ones in one transaction, leaving every other
    /// encounter as stored. The upsert is atomic per row, so a concurrent save of the same encounter wins or loses
    /// whole.</summary>
    private static async Task MergeAsync(
        PlannerDbContext db,
        GuildRaidSeason season,
        IReadOnlyList<(EncounterKey Key, string? Text)> changes,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var guild = season.GuildId.Value;
        var seasonNumber = season.SeasonNumber;
        var stored = changes.Where(change => change.Text is not null).ToList();
        var cleared = changes.Where(change => change.Text is null).ToList();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            if (stored.Count > 0)
            {
                var difficulties = stored.Select(change => change.Key.Difficulty.ToString()).ToArray();
                var sets = stored.Select(change => change.Key.Set).ToArray();
                var indexes = stored.Select(change => change.Key.EncounterIndex).ToArray();
                var texts = stored.Select(change => change.Text!).ToArray();
                await db.Database.ExecuteSqlAsync(
                    $"""
                    INSERT INTO guild_raid_modifiers (guild_id, season_number, difficulty, set, encounter_index, text, created_at, updated_at)
                    SELECT {guild}, {seasonNumber}, item.difficulty, item.set, item.encounter_index, item.text, {now}, {now}
                    FROM unnest({difficulties}, {sets}, {indexes}, {texts}) AS item(difficulty, set, encounter_index, text)
                    ON CONFLICT (guild_id, season_number, difficulty, set, encounter_index) DO UPDATE
                        SET text = excluded.text, updated_at = excluded.updated_at
                    """,
                    ct);
            }

            if (cleared.Count > 0)
            {
                var difficulties = cleared.Select(change => change.Key.Difficulty.ToString()).ToArray();
                var sets = cleared.Select(change => change.Key.Set).ToArray();
                var indexes = cleared.Select(change => change.Key.EncounterIndex).ToArray();
                await db.Database.ExecuteSqlAsync(
                    $"""
                    DELETE FROM guild_raid_modifiers AS modifier
                    USING unnest({difficulties}, {sets}, {indexes}) AS item(difficulty, set, encounter_index)
                    WHERE modifier.guild_id = {guild} AND modifier.season_number = {seasonNumber}
                        AND modifier.difficulty = item.difficulty AND modifier.set = item.set
                        AND modifier.encounter_index = item.encounter_index
                    """,
                    ct);
            }

            await transaction.CommitAsync(ct);
        });
    }

    /// <returns>Each change with its trimmed text, or <see langword="null"/> to clear it.</returns>
    private List<(EncounterKey Key, string? Text)> Validate(List<GuildRaidModifierChange>? modifiers)
    {
        if (modifiers is not { Count: > 0 })
        {
            AddError(request => request.Modifiers!, "List at least one encounter.");
            return [];
        }

        if (modifiers.Any(change => change is not { Difficulty: not null, Set: not null, EncounterIndex: not null }))
        {
            AddError(request => request.Modifiers!, "Each item needs a difficulty, a set and an encounter index.");
            return [];
        }

        var changes = modifiers
            .Select(change => (
                Key: new EncounterKey(change.Difficulty!.Value, change.Set!.Value, change.EncounterIndex!.Value),
                Text: string.IsNullOrWhiteSpace(change.Text) ? null : change.Text.Trim()))
            .ToList();
        if (changes.DistinctBy(change => change.Key).Count() != changes.Count)
        {
            AddError(request => request.Modifiers!, "Each encounter can be listed once.");
        }

        if (changes.Any(change => change.Text is { } text
                && (text.Length > GuildRaidModifier.MaxTextLength || text.Any(char.IsControl))))
        {
            AddError(request => request.Modifiers!,
                $"A modifier is at most {GuildRaidModifier.MaxTextLength} characters, without control characters.");
        }

        return changes;
    }

    private readonly record struct EncounterKey(GuildRaidDifficulty Difficulty, int Set, int EncounterIndex);
}
