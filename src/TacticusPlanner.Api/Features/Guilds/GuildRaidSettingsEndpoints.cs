using System.Text.Json.Serialization;
using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Features.FeatureFlags;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.Domain.Guilds;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>A Guild Raid page a role group can land on. Every handout page is listed, built or not; the client picks
/// a fallback for one it lacks.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GuildRaidPage>))]
public enum GuildRaidPage
{
    [JsonStringEnumMemberName("overview")]
    Overview,

    [JsonStringEnumMemberName("yourOverview")]
    YourOverview,

    [JsonStringEnumMemberName("damage")]
    Damage,

    [JsonStringEnumMemberName("leaderboard")]
    Leaderboard,

    [JsonStringEnumMemberName("loops")]
    Loops,

    [JsonStringEnumMemberName("performance")]
    Performance,

    [JsonStringEnumMemberName("history")]
    History,

    [JsonStringEnumMemberName("tokens")]
    Tokens,

    [JsonStringEnumMemberName("readiness")]
    Readiness,
}

/// <param name="Leaders">For Leaders, Co-Leaders and Officers.</param>
/// <param name="Members">For Members.</param>
public sealed record GuildRaidFirstPage(GuildRaidPage Leaders, GuildRaidPage Members);

/// <summary>The Guild Raid pages a role group does not see. Leaders and Co-Leaders see every page, and everyone sees
/// Your overview.</summary>
/// <param name="Officers">Hidden from Officers; empty when they see every page.</param>
/// <param name="Members">Hidden from Members; empty when they see every page.</param>
public sealed record GuildRaidHiddenPages(IReadOnlyList<GuildRaidPage> Officers, IReadOnlyList<GuildRaidPage> Members);

/// <summary>What the summary hides from callers below Whole guild. Leaders, Co-Leaders and Whole guild see every name
/// and team, and everyone sees their own.</summary>
/// <param name="TeamMinimumPlayers">A team shows on others' top hits once at least this many players used it on the
/// encounter, 1 to 10; 1 shows every team. The team breakdown lists only such teams, at every level.</param>
/// <param name="ShowNames">Whether others' top hits carry the player for callers with a confirmed claim.</param>
public sealed record GuildRaidPrivacy(int TeamMinimumPlayers, bool ShowNames)
{
    public const int MinTeamMinimumPlayers = 1;
    public const int MaxTeamMinimumPlayers = 10;

    /// <summary>A team three players used, and no names.</summary>
    public static readonly GuildRaidPrivacy Default = new(3, false);
}

/// <param name="Bosses">The default boss × rarity pairs; <see langword="null"/> for the summary's automatic pick.</param>
public sealed record GuildRaidDefaultFilter(
    IReadOnlyList<GuildRaidBossPick>? Bosses,
    GuildRaidEncounterFilter Encounters,
    GuildRaidDamageFilter Damage,
    GuildRaidKillsFilter Kills);

/// <param name="Label">The label every guildmate already sees for that player.</param>
public sealed record GuildRaidSettingsChange(Guid PlayerId, string? Label);

/// <param name="Revision">0 while nothing is stored; send it back to save.</param>
/// <param name="UpdatedAt">When the settings were saved last; <see langword="null"/> before the first save.</param>
/// <param name="UpdatedBy">The guild player who saved last; <see langword="null"/> before the first save or once that
/// player is gone.</param>
/// <param name="HiddenPages">The pages each role group does not see; the client leaves them out of the nav and sends
/// their routes to the first page the role group does see.</param>
/// <param name="Privacy">What the summary hides below Whole guild.</param>
public sealed record GuildRaidSettingsResponse(
    GuildRaidFirstPage FirstPage,
    GuildRaidHiddenPages HiddenPages,
    GuildRaidPrivacy Privacy,
    GuildRaidDefaultFilter DefaultFilter,
    long Revision,
    DateTimeOffset? UpdatedAt,
    GuildRaidSettingsChange? UpdatedBy);

/// <summary>Maps the stored row to and from the contract, with the defaults for a guild without one.</summary>
internal static class GuildRaidSettingsView
{
    public static readonly GuildRaidFirstPage DefaultFirstPage = new(GuildRaidPage.Overview, GuildRaidPage.YourOverview);

    /// <summary>The guild Overview is for leaders and Officers until a leader shows it to Members.</summary>
    public static readonly GuildRaidHiddenPages DefaultHiddenPages = new([], [GuildRaidPage.Overview]);

    public static readonly GuildRaidDefaultFilter DefaultFilter = new(
        null, GuildRaidEncounterFilter.All, GuildRaidDamageFilter.Battle, GuildRaidKillsFilter.Exclude);

    /// <param name="settings">The stored row with <see cref="GuildRaidSettings.UpdatedByPlayer"/> loaded, or
    /// <see langword="null"/> for the defaults.</param>
    public static GuildRaidSettingsResponse Response(Guild guild, GuildMember caller, GuildRaidSettings? settings)
    {
        if (settings is null)
        {
            return new GuildRaidSettingsResponse(
                DefaultFirstPage, DefaultHiddenPages, GuildRaidPrivacy.Default, DefaultFilter, 0, null, null);
        }

        var updatedBy = settings.UpdatedByPlayer is { } player
            ? new GuildRaidSettingsChange(
                player.Id.Value,
                GuildRaidPlayers.Resolve([player], guild.Members, caller.TacticusUserIdHash).Values.Single().Label)
            : null;

        return new GuildRaidSettingsResponse(
            new GuildRaidFirstPage(
                Parse(settings.FirstPageLeaders, DefaultFirstPage.Leaders),
                Parse(settings.FirstPageMembers, DefaultFirstPage.Members)),
            new GuildRaidHiddenPages(Pages(settings.HiddenPagesOfficers), Pages(settings.HiddenPagesMembers)),
            new GuildRaidPrivacy(settings.TeamMinimumPlayers, settings.ShowNames),
            new GuildRaidDefaultFilter(
                settings.FilterBosses?.Select(pick => new GuildRaidBossPick(pick.BossId, pick.Difficulty)).ToList(),
                Parse(settings.FilterEncounters, DefaultFilter.Encounters),
                Parse(settings.FilterDamage, DefaultFilter.Damage),
                Parse(settings.FilterKills, DefaultFilter.Kills)),
            settings.Revision,
            settings.UpdatedAt,
            updatedBy);
    }

    /// <summary>The stored pages this API still knows, in rail order.</summary>
    private static List<GuildRaidPage> Pages(IEnumerable<string> stored) =>
        [.. stored.Select(value => Enum.TryParse<GuildRaidPage>(value, out var page) ? page : (GuildRaidPage?)null)
            .OfType<GuildRaidPage>().Distinct().Order()];

    private static T Parse<T>(string value, T fallback)
        where T : struct, Enum => Enum.TryParse<T>(value, out var parsed) ? parsed : fallback;
}

public sealed class GetGuildRaidSettingsEndpoint : EndpointWithoutRequest<GuildRaidSettingsResponse>
{
    public override void Configure()
    {
        Get("guild/raid/settings");
        this.RequireFeature(FeatureFlags.FeatureFlags.GuildRaidPerformance);
        Summary(summary =>
        {
            summary.Summary = "Reads the guild's Guild Raid settings: the first page and the hidden pages per role group, "
                + "what the summary hides below Whole guild, and the default filters.";
            summary.Description = "For any linked member, whatever their role, claim or raid access: the defaults while "
                + "none are stored. Never calls the Tacticus API.";
            summary.Response<GuildRaidSettingsResponse>(StatusCodes.Status200OK, "The effective settings.");
            summary.Response(StatusCodes.Status401Unauthorized, "The request is missing required identity claims.");
            summary.Response(StatusCodes.Status404NotFound, "The authenticated account/profile has not been provisioned.");
            summary.Response(StatusCodes.Status409Conflict, "guildNotLinked: no registered guild is linked to the caller.");
        });
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var db = Resolve<PlannerDbContext>();
        if (await GuildRaidReadAccess.ResolveCallerAsync(this, db, ProcessorState<CurrentUserState>().ProfileId, ct)
            is not { } linked)
        {
            return;
        }

        var (guild, caller) = linked;

        var settings = await db.GuildRaidSettings.AsNoTracking()
            .Include(entity => entity.UpdatedByPlayer)
            .SingleOrDefaultAsync(entity => entity.GuildId == guild.Id, ct);
        await Send.OkAsync(GuildRaidSettingsView.Response(guild, caller, settings), ct);
    }
}

/// <param name="Leaders">Required.</param>
/// <param name="Members">Required.</param>
public sealed record GuildRaidFirstPageRequest(GuildRaidPage? Leaders, GuildRaidPage? Members);

/// <param name="Officers">Required; empty when Officers see every page. Never Your overview.</param>
/// <param name="Members">Required; empty when Members see every page. Never Your overview.</param>
public sealed record GuildRaidHiddenPagesRequest(List<GuildRaidPage>? Officers, List<GuildRaidPage>? Members);

/// <param name="TeamMinimumPlayers">Required; 1 to 10.</param>
/// <param name="ShowNames">Required.</param>
public sealed record GuildRaidPrivacyRequest(int? TeamMinimumPlayers, bool? ShowNames);

/// <param name="BossId">The main boss's unit set; required.</param>
/// <param name="Difficulty">Required.</param>
public sealed record GuildRaidBossPickRequest(string? BossId, GuildRaidDifficulty? Difficulty);

/// <param name="Bosses"><see langword="null"/> for the automatic pick, else 1 to 40 distinct pairs.</param>
/// <param name="Encounters">Required.</param>
/// <param name="Damage">Required.</param>
/// <param name="Kills">Required.</param>
public sealed record GuildRaidDefaultFilterRequest(
    List<GuildRaidBossPickRequest>? Bosses,
    GuildRaidEncounterFilter? Encounters,
    GuildRaidDamageFilter? Damage,
    GuildRaidKillsFilter? Kills);

/// <param name="Revision">The revision the caller read; required.</param>
/// <param name="FirstPage">Required.</param>
/// <param name="HiddenPages">Required.</param>
/// <param name="Privacy">Required.</param>
/// <param name="DefaultFilter">Required.</param>
public sealed record SetGuildRaidSettingsRequest(
    long? Revision,
    GuildRaidFirstPageRequest? FirstPage,
    GuildRaidHiddenPagesRequest? HiddenPages,
    GuildRaidPrivacyRequest? Privacy,
    GuildRaidDefaultFilterRequest? DefaultFilter);

public sealed class SetGuildRaidSettingsEndpoint : Endpoint<SetGuildRaidSettingsRequest, GuildRaidSettingsResponse>
{
    public const int MaxBosses = 40;

    public override void Configure()
    {
        Put("guild/raid/settings");
        this.RequireFeature(FeatureFlags.FeatureFlags.GuildRaidPerformance);
        Summary(summary =>
        {
            summary.Summary = "Replaces the guild's Guild Raid settings.";
            summary.Description = "For a confirmed Leader or Co-Leader. Send the revision you read; another change since "
                + "answers 409 concurrency. Records the time and the caller's guild player. A boss pair is not checked "
                + "against the stored seasons. Applies to the next read and never calls the Tacticus API.";
            summary.Response<GuildRaidSettingsResponse>(StatusCodes.Status200OK, "The stored settings.");
            summary.Response(StatusCodes.Status400BadRequest,
                "A field is missing or unknown, a hidden page is listed twice for a role group or is Your overview, "
                + "the team minimum is outside 1 to 10, or the boss pairs are "
                + "empty, over 40, duplicated or have a blank boss id.");
            summary.Response(StatusCodes.Status401Unauthorized, "The request is missing required identity claims.");
            summary.Response(StatusCodes.Status403Forbidden,
                "guildVerificationRequired: the caller is not a confirmed Leader or Co-Leader.");
            summary.Response(StatusCodes.Status404NotFound, "The authenticated account/profile has not been provisioned.");
            summary.Response(StatusCodes.Status409Conflict, "guildNotLinked, or concurrency.");
        });
    }

    public override async Task HandleAsync(SetGuildRaidSettingsRequest req, CancellationToken ct)
    {
        Validate(req);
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

        var (guild, caller) = access;

        var settings = await db.GuildRaidSettings.SingleOrDefaultAsync(entity => entity.GuildId == guild.Id, ct);
        if (req.Revision != (settings?.Revision ?? 0))
        {
            await SendConcurrencyAsync(ct);
            return;
        }

        var (firstPage, filter) = (req.FirstPage!, req.DefaultFilter!);
        if (settings is null)
        {
            settings = new GuildRaidSettings
            {
                GuildId = guild.Id,
                FirstPageLeaders = string.Empty,
                FirstPageMembers = string.Empty,
                FilterEncounters = string.Empty,
                FilterDamage = string.Empty,
                FilterKills = string.Empty,
            };
            db.GuildRaidSettings.Add(settings);
        }

        settings.FirstPageLeaders = firstPage.Leaders!.Value.ToString();
        settings.FirstPageMembers = firstPage.Members!.Value.ToString();
        settings.HiddenPagesOfficers = [.. req.HiddenPages!.Officers!.Order().Select(page => page.ToString())];
        settings.HiddenPagesMembers = [.. req.HiddenPages.Members!.Order().Select(page => page.ToString())];
        settings.TeamMinimumPlayers = req.Privacy!.TeamMinimumPlayers!.Value;
        settings.ShowNames = req.Privacy.ShowNames!.Value;
        settings.FilterBosses = filter.Bosses?.Select(pick => new GuildRaidSettingsBossPick(pick.BossId!.Trim(), pick.Difficulty!.Value))
            .ToList();
        settings.FilterEncounters = filter.Encounters!.Value.ToString();
        settings.FilterDamage = filter.Damage!.Value.ToString();
        settings.FilterKills = filter.Kills!.Value.ToString();
        settings.UpdatedByPlayer = caller.TacticusUserIdHash is { } hash
            ? await db.GuildPlayers.SingleOrDefaultAsync(player => player.GuildId == guild.Id && player.TacticusUserIdHash == hash, ct)
            : null;
        settings.UpdatedByPlayerId = settings.UpdatedByPlayer?.Id;
        // A save always counts as a change, so the revision and the time move even when every value is the same.
        if (db.Entry(settings).State == EntityState.Unchanged)
        {
            db.Entry(settings).State = EntityState.Modified;
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (Exception exception) when (exception is DbUpdateConcurrencyException
            || exception is DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } })
        {
            // Another leader saved first: a newer revision, or the first row inserted meanwhile.
            db.ChangeTracker.Clear();
            await SendConcurrencyAsync(ct);
            return;
        }

        await Send.OkAsync(GuildRaidSettingsView.Response(guild, caller, settings), ct);
    }

    private Task SendConcurrencyAsync(CancellationToken ct) =>
        this.SendProblemAsync(
            StatusCodes.Status409Conflict, ct, "The Guild Raid settings changed since they were read. Reload and retry.",
            GuildManagerAccess.ConcurrencyIssueCode);

    private void Validate(SetGuildRaidSettingsRequest req)
    {
        if (req.Revision is not >= 0)
        {
            AddError(request => request.Revision!, "Revision is required.");
        }

        if (req.FirstPage is not { Leaders: not null, Members: not null })
        {
            AddError(request => request.FirstPage!, "First page needs a page for Leaders and for Members.");
        }

        if (req.HiddenPages is not { Officers: { } officers, Members: { } members })
        {
            AddError(request => request.HiddenPages!, "Hidden pages needs a list for Officers and for Members (empty for none).");
        }
        else if (officers.Distinct().Count() != officers.Count || members.Distinct().Count() != members.Count)
        {
            AddError(request => request.HiddenPages!, "Each hidden page can be listed once per role group.");
        }
        else if (officers.Contains(GuildRaidPage.YourOverview) || members.Contains(GuildRaidPage.YourOverview))
        {
            AddError(request => request.HiddenPages!, "Your overview is shown to everyone and cannot be hidden.");
        }

        if (req.Privacy is not { TeamMinimumPlayers: { } minimum, ShowNames: not null })
        {
            AddError(request => request.Privacy!, "Privacy needs a team minimum and whether names show.");
        }
        else if (minimum is < GuildRaidPrivacy.MinTeamMinimumPlayers or > GuildRaidPrivacy.MaxTeamMinimumPlayers)
        {
            AddError(
                request => request.Privacy!.TeamMinimumPlayers!,
                $"The team minimum is {GuildRaidPrivacy.MinTeamMinimumPlayers} to {GuildRaidPrivacy.MaxTeamMinimumPlayers} players.");
        }

        if (req.DefaultFilter is not { Encounters: not null, Damage: not null, Kills: not null } filter)
        {
            AddError(request => request.DefaultFilter!, "Default filter needs Encounters, Damage and Kills.");
            return;
        }

        if (filter.Bosses is not { } bosses)
        {
            return;
        }

        if (bosses.Count is 0 or > MaxBosses)
        {
            AddError(request => request.DefaultFilter!.Bosses!, $"Send null for the automatic pick, or 1 to {MaxBosses} boss pairs.");
        }
        else if (bosses.Any(pick => string.IsNullOrWhiteSpace(pick?.BossId) || pick.Difficulty is null))
        {
            AddError(request => request.DefaultFilter!.Bosses!, "Each boss pair needs a boss id and a difficulty.");
        }
        else if (bosses.DistinctBy(pick => (pick.BossId!.Trim(), pick.Difficulty)).Count() != bosses.Count)
        {
            AddError(request => request.DefaultFilter!.Bosses!, "Each boss pair can be listed once.");
        }
    }
}
