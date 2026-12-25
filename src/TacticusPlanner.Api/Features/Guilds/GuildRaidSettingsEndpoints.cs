using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.Domain.Guilds;
using TacticusPlanner.GameCatalog;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Guilds;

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

    /// <summary>What a guild with nothing stored hides (<see cref="GuildRaidSettings.Default"/>).</summary>
    public static readonly GuildRaidPrivacy Default =
        new(GuildRaidSettings.Default.TeamMinimumPlayers, GuildRaidSettings.Default.ShowNames);
}

/// <param name="Bosses">The default boss × rarity pairs; <see langword="null"/> for the summary's automatic pick.</param>
public sealed record GuildRaidDefaultFilter(
    IReadOnlyList<GuildRaidBossPick>? Bosses,
    GuildRaidEncounterFilter Encounters,
    GuildRaidDamageFilter Damage,
    GuildRaidKillsFilter Kills);

/// <summary>The guild's expectations for raid tokens, which colour the Tokens page.</summary>
/// <param name="Mode">How a season's tokens are counted: <see cref="PerSeason"/>, or <see cref="PerDay"/> × the
/// season's token days.</param>
/// <param name="FullSpendAt">Spending this many or more is a full spend.</param>
/// <param name="WarnBelow">Spending fewer falls short; at most <paramref name="FullSpendAt"/>.</param>
/// <param name="AllowPersonalBands">Whether each player may colour the Tokens page with their own bands.</param>
public sealed record GuildRaidTokens(
    GuildRaidTokensMode Mode, int PerSeason, int PerDay, int FullSpendAt, int WarnBelow, bool AllowPersonalBands)
{
    public static GuildRaidTokens From(GuildRaidTokensSettings tokens) =>
        new(tokens.Mode, tokens.PerSeason, tokens.PerDay, tokens.FullSpendAt, tokens.WarnBelow, tokens.AllowPersonalBands);
}

/// <param name="Label">The label every guildmate already sees for that player.</param>
public sealed record GuildRaidSettingsChange(Guid PlayerId, string? Label);

/// <param name="Revision">0 while nothing is stored; send it back to save.</param>
/// <param name="UpdatedAt">When the settings were saved last; <see langword="null"/> before the first save.</param>
/// <param name="UpdatedBy">The guild player who saved last; <see langword="null"/> before the first save or once that
/// player is gone.</param>
/// <param name="HiddenPages">The pages each role group does not see; the client leaves them out of the nav and sends
/// their routes to the first page the role group does see.</param>
/// <param name="Privacy">What the summary hides below Whole guild.</param>
/// <param name="Tokens">The tokens expectations; the defaults while none are stored.</param>
public sealed record GuildRaidSettingsResponse(
    GuildRaidFirstPage FirstPage,
    GuildRaidHiddenPages HiddenPages,
    GuildRaidPrivacy Privacy,
    GuildRaidDefaultFilter DefaultFilter,
    GuildRaidTokens Tokens,
    long Revision,
    DateTimeOffset? UpdatedAt,
    GuildRaidSettingsChange? UpdatedBy);

/// <summary>Maps the stored document to the contract.</summary>
internal static class GuildRaidSettingsView
{
    /// <param name="updatedBy">The player <see cref="GuildRaidSettings.UpdatedByPlayerId"/> names, when still in the
    /// guild.</param>
    public static GuildRaidSettingsResponse Response(
        Guild guild, GuildMember caller, GuildRaidSettings settings, GuildPlayer? updatedBy) =>
        new(
            new GuildRaidFirstPage(settings.FirstPageOf(GuildRole.Leader), settings.FirstPageOf(GuildRole.Member)),
            new GuildRaidHiddenPages(settings.HiddenPagesOf(GuildRole.Officer), settings.HiddenPagesOf(GuildRole.Member)),
            new GuildRaidPrivacy(settings.TeamMinimumPlayers, settings.ShowNames),
            new GuildRaidDefaultFilter(
                settings.FilterBosses?.Select(pick => new GuildRaidBossPick(pick.BossId, pick.Difficulty)).ToList(),
                settings.FilterEncounters,
                settings.FilterDamage,
                settings.FilterKills),
            GuildRaidTokens.From(settings.Tokens),
            settings.Revision,
            settings.UpdatedAt,
            updatedBy is null
                ? null
                : new GuildRaidSettingsChange(
                    updatedBy.Id.Value,
                    GuildRaidPlayers.Resolve([updatedBy], guild.Members, caller.TacticusUserIdHash).Values.Single().Label));

    /// <summary>The caller's guild player, recorded as who saved last.</summary>
    public static async Task<GuildPlayer?> SavedByAsync(
        PlannerDbContext db, GuildId guildId, GuildMember caller, CancellationToken ct) =>
        caller.TacticusUserIdHash is { } hash
            ? await db.GuildPlayers.AsNoTracking()
                .SingleOrDefaultAsync(player => player.GuildId == guildId && player.TacticusUserIdHash == hash, ct)
            : null;

    /// <summary>The guild player who saved last, unless they have left the guild's players since.</summary>
    public static async Task<GuildPlayer?> UpdatedByAsync(
        PlannerDbContext db, GuildId guildId, GuildRaidSettings settings, CancellationToken ct) =>
        settings.UpdatedByPlayerId is { } id
            ? await db.GuildPlayers.AsNoTracking()
                .SingleOrDefaultAsync(player => player.Id == GuildPlayerId.From(id) && player.GuildId == guildId, ct)
            : null;
}

public sealed class GetGuildRaidSettingsEndpoint : EndpointWithoutRequest<GuildRaidSettingsResponse>
{
    public override void Configure()
    {
        Get("guild/raid/settings");
        Summary(summary =>
        {
            summary.Summary = "Reads the guild's Guild Raid settings: the first page and the hidden pages per role group, "
                + "what the summary hides below Whole guild, the default filters, and the tokens expectations.";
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

        var settings = guild.RaidSettings ?? GuildRaidSettings.Default;
        var updatedBy = await GuildRaidSettingsView.UpdatedByAsync(db, guild.Id, settings, ct);
        await Send.OkAsync(GuildRaidSettingsView.Response(guild, caller, settings, updatedBy), ct);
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

/// <param name="Mode">Required.</param>
/// <param name="PerSeason">Required; 1 to 100.</param>
/// <param name="PerDay">Required; 1 to 10.</param>
/// <param name="FullSpendAt">Required; 0 to the season's tokens in the chosen mode.</param>
/// <param name="WarnBelow">Required; 0 to <paramref name="FullSpendAt"/>.</param>
/// <param name="AllowPersonalBands">Required.</param>
public sealed record GuildRaidTokensRequest(
    GuildRaidTokensMode? Mode,
    int? PerSeason,
    int? PerDay,
    int? FullSpendAt,
    int? WarnBelow,
    bool? AllowPersonalBands);

/// <param name="Revision">The revision the caller read; required.</param>
/// <param name="FirstPage">Required.</param>
/// <param name="HiddenPages">Required.</param>
/// <param name="Privacy">Required.</param>
/// <param name="DefaultFilter">Required.</param>
/// <param name="Tokens">Optional: null keeps the stored tokens expectations, so a client that predates them keeps
/// saving the rest.</param>
public sealed record SetGuildRaidSettingsRequest(
    long? Revision,
    GuildRaidFirstPageRequest? FirstPage,
    GuildRaidHiddenPagesRequest? HiddenPages,
    GuildRaidPrivacyRequest? Privacy,
    GuildRaidDefaultFilterRequest? DefaultFilter,
    GuildRaidTokensRequest? Tokens = null);

public sealed class SetGuildRaidSettingsEndpoint : Endpoint<SetGuildRaidSettingsRequest, GuildRaidSettingsResponse>
{
    public const int MaxBosses = 40;

    public override void Configure()
    {
        Put("guild/raid/settings");
        Summary(summary =>
        {
            summary.Summary = "Replaces the guild's Guild Raid settings.";
            summary.Description = "For a confirmed Leader or Co-Leader. Send the revision you read; another change since "
                + "answers 409 concurrency. Records the time and the caller's guild player. A boss pair is not checked "
                + "against the stored seasons. Leaving tokens out keeps the stored tokens expectations. Applies to the "
                + "next read and never calls the Tacticus API.";
            summary.Response<GuildRaidSettingsResponse>(StatusCodes.Status200OK, "The stored settings.");
            summary.Response(StatusCodes.Status400BadRequest,
                "A field is missing or unknown, a hidden page is listed twice for a role group or is Your overview, "
                + "the team minimum is outside 1 to 10, or the boss pairs are "
                + "empty, over 40, duplicated or have a blank boss id, or tokens are incomplete, out of range or have "
                + "Warn below over Full spend at or Full spend at over the season's tokens.");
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

        var savedBy = await GuildRaidSettingsView.SavedByAsync(db, guild.Id, caller, ct);
        var (hiddenPages, privacy, filter) = (req.HiddenPages!, req.Privacy!, req.DefaultFilter!);
        var (leadersPage, membersPage) = (req.FirstPage!.Leaders!.Value, req.FirstPage.Members!.Value);
        var now = Resolve<TimeProvider>().GetUtcNow();

        // A save always counts as a change, so the revision and the time move even when every value is the same.
        var saved = await GuildRaidSettingsStore.UpdateAsync(db, guild.Id, current => current.Revision != req.Revision
            ? null
            : current with
            {
                Revision = current.Revision + 1,
                UpdatedAt = now,
                UpdatedByPlayerId = savedBy?.Id.Value,
                FirstPage = new Dictionary<GuildRole, GuildRaidPage>
                {
                    [GuildRole.Leader] = leadersPage,
                    [GuildRole.CoLeader] = leadersPage,
                    [GuildRole.Officer] = leadersPage,
                    [GuildRole.Member] = membersPage,
                },
                HiddenPages = new Dictionary<GuildRole, IReadOnlyList<GuildRaidPage>>
                {
                    [GuildRole.Officer] = [.. hiddenPages.Officers!.Order()],
                    [GuildRole.Member] = [.. hiddenPages.Members!.Order()],
                },
                TeamMinimumPlayers = privacy.TeamMinimumPlayers!.Value,
                ShowNames = privacy.ShowNames!.Value,
                FilterBosses = filter.Bosses?
                    .Select(pick => new GuildRaidSettingsBossPick(pick.BossId!.Trim(), pick.Difficulty!.Value))
                    .ToList(),
                FilterEncounters = filter.Encounters!.Value,
                FilterDamage = filter.Damage!.Value,
                FilterKills = filter.Kills!.Value,
                Tokens = req.Tokens is { } tokens
                    ? new GuildRaidTokensSettings
                    {
                        Mode = tokens.Mode!.Value,
                        PerSeason = tokens.PerSeason!.Value,
                        PerDay = tokens.PerDay!.Value,
                        FullSpendAt = tokens.FullSpendAt!.Value,
                        WarnBelow = tokens.WarnBelow!.Value,
                        AllowPersonalBands = tokens.AllowPersonalBands!.Value,
                    }
                    : current.Tokens,
            }, ct);
        if (saved is null)
        {
            // Another leader saved first.
            await SendConcurrencyAsync(ct);
            return;
        }

        await Send.OkAsync(GuildRaidSettingsView.Response(guild, caller, saved, savedBy), ct);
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

        ValidateTokens(req.Tokens);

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

    private void ValidateTokens(GuildRaidTokensRequest? tokens)
    {
        if (tokens is null)
        {
            return;
        }

        if (tokens is not
            {
                Mode: { } mode, PerSeason: { } perSeason, PerDay: { } perDay, FullSpendAt: { } fullSpendAt,
                WarnBelow: { } warnBelow, AllowPersonalBands: not null,
            })
        {
            AddError(request => request.Tokens!, "Tokens needs a mode, tokens per season and per day, both bands and whether "
                + "people may change the bands.");
            return;
        }

        if (perSeason is < GuildRaidTokensSettings.MinPerSeason or > GuildRaidTokensSettings.MaxPerSeason)
        {
            AddError(request => request.Tokens!.PerSeason!,
                $"Tokens per season is {GuildRaidTokensSettings.MinPerSeason} to {GuildRaidTokensSettings.MaxPerSeason}.");
            return;
        }

        if (perDay is < GuildRaidTokensSettings.MinPerDay or > GuildRaidTokensSettings.MaxPerDay)
        {
            AddError(request => request.Tokens!.PerDay!,
                $"Tokens per day is {GuildRaidTokensSettings.MinPerDay} to {GuildRaidTokensSettings.MaxPerDay}.");
            return;
        }

        var maximum = new GuildRaidTokensSettings { Mode = mode, PerSeason = perSeason, PerDay = perDay }
            .TokensPerSeason(GuildRaidSeasonCalendar.From(Resolve<IGameCatalogProvider>())?.TokenDays);
        if (!GuildRaidTokensSettings.BandsAreValid(warnBelow, fullSpendAt, maximum))
        {
            // On the field that is out of range, so the client can point at it.
            var message = $"The bands need 0 ≤ Warn below ≤ Full spend at ≤ {maximum}, the season's tokens.";
            if (GuildRaidTokensSettings.BandsAreOrdered(warnBelow, fullSpendAt))
            {
                AddError(request => request.Tokens!.FullSpendAt!, message);
            }
            else
            {
                AddError(request => request.Tokens!.WarnBelow!, message);
            }
        }
    }
}
