using System.Diagnostics.CodeAnalysis;
using System.Net;
using Refit;
using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.Guilds;
using TacticusPlanner.Persistence.Encryption;
using TacticusPlanner.TacticusApi;
using TacticusPlanner.TacticusApi.Models.GuildRaid;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>How reading a past season from Tacticus went.</summary>
public enum GuildRaidPastSeasonOutcome
{
    /// <summary>The season was read; its attacks may be empty.</summary>
    Read,

    /// <summary>Tacticus answered 404: it does not serve the season.</summary>
    NotFound,

    /// <summary>The answer had no entries list, was for another season, or had no season config.</summary>
    Unreadable,
}

/// <param name="SeasonConfigId">The season's config id; set when <paramref name="Outcome"/> is
/// <see cref="GuildRaidPastSeasonOutcome.Read"/>.</param>
/// <param name="Attacks">The mapped entries, without a season id.</param>
/// <param name="Skipped">Entries that could not be mapped.</param>
public sealed record GuildRaidPastSeasonRead(
    GuildRaidPastSeasonOutcome Outcome,
    int SeasonNumber,
    string? SeasonConfigId,
    IReadOnlyList<GuildRaidAttack> Attacks,
    int Skipped)
{
    public static GuildRaidPastSeasonRead Failed(GuildRaidPastSeasonOutcome outcome, int seasonNumber) =>
        new(outcome, seasonNumber, null, [], 0);
}

/// <summary>
/// Reads one past Guild Raid season from Tacticus and maps its entries (spec: guild-raid-current-status, "The season
/// that ended is read once more"; guild-raid-season-history). It stores nothing: the ended-season read stores the hits,
/// a load stores their summary.
/// </summary>
public sealed partial class GuildRaidPastSeasonReader(
    ITacticusApi tacticusApi,
    IColumnHashService hashService,
    ILogger<GuildRaidPastSeasonReader> logger)
{
    /// <summary>Upstream failures other than a 404 are thrown to the caller.</summary>
    public async Task<GuildRaidPastSeasonRead> ReadAsync(
        GuildId guildId, string guildApiToken, int seasonNumber, CancellationToken ct)
    {
        GuildRaidResponse? response;
        try
        {
            response = await tacticusApi.GetGuildRaidBySeasonAsync(guildApiToken, seasonNumber, ct);
        }
        catch (ApiException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return GuildRaidPastSeasonRead.Failed(GuildRaidPastSeasonOutcome.NotFound, seasonNumber);
        }

        if (response?.Entries is null)
        {
            LogSeasonUnreadable(logger, guildId, seasonNumber);
            return GuildRaidPastSeasonRead.Failed(GuildRaidPastSeasonOutcome.Unreadable, seasonNumber);
        }

        if (response.Season != seasonNumber)
        {
            LogSeasonMismatch(logger, guildId, seasonNumber, response.Season);
            return GuildRaidPastSeasonRead.Failed(GuildRaidPastSeasonOutcome.Unreadable, seasonNumber);
        }

        if (string.IsNullOrWhiteSpace(response.SeasonConfigId))
        {
            LogSeasonWithoutConfig(logger, guildId, seasonNumber);
            return GuildRaidPastSeasonRead.Failed(GuildRaidPastSeasonOutcome.Unreadable, seasonNumber);
        }

        var attacks = new List<GuildRaidAttack>(response.Entries.Count);
        var skipped = 0;
        foreach (var entry in response.Entries)
        {
            // One unmappable entry is skipped, never the whole season: a past season is read only once.
            if (TryBuildPastAttack(entry, out var attack))
            {
                attacks.Add(attack);
            }
            else
            {
                skipped++;
            }
        }

        return new GuildRaidPastSeasonRead(
            GuildRaidPastSeasonOutcome.Read, seasonNumber, response.SeasonConfigId, attacks, skipped);
    }

    /// <summary>Maps one past entry; false when it is malformed or holds a value the mapping does not know.</summary>
    private bool TryBuildPastAttack(GuildRaidEntry entry, [NotNullWhen(true)] out GuildRaidAttack? attack)
    {
        try
        {
            return GuildRaidEntryNormalizer.TryBuildPastAttack(entry, hashService, out attack);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            attack = null;
            return false;
        }
    }

    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Warning,
        Message = "Guild {GuildId} asked for Guild Raid season {SeasonNumber} and got {ReturnedSeasonNumber}."
    )]
    private static partial void LogSeasonMismatch(ILogger logger, GuildId guildId, int seasonNumber, int returnedSeasonNumber);

    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Error,
        Message = "Guild Raid season {SeasonNumber} of guild {GuildId} could not be read."
    )]
    private static partial void LogSeasonUnreadable(ILogger logger, GuildId guildId, int seasonNumber);

    [LoggerMessage(
        EventId = 3,
        Level = LogLevel.Warning,
        Message = "Guild {GuildId} asked for Guild Raid season {SeasonNumber} and got it without a season config."
    )]
    private static partial void LogSeasonWithoutConfig(ILogger logger, GuildId guildId, int seasonNumber);
}
