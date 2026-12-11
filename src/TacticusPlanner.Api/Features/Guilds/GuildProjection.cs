using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.Guilds;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>
/// Builds the "registered guild" API projection shared by GetMyGuildEndpoint, RegisterGuildEndpoint, and
/// SyncMyGuildEndpoint. Masking (<see cref="SecretMasker"/>) is applied here, before any response object is
/// constructed, so a full Tacticus user id never reaches a response type.
/// </summary>
public static class GuildProjection
{
    /// <param name="assignedNames">The names leaders gave the guild's players, by
    /// <see cref="GuildClaimEvaluator.Key"/> of their hash; see <see cref="LoadAssignedNamesAsync"/>.</param>
    public static RegisteredGuildResponse Build(
        Guild guild, GuildMember callerMember, IReadOnlyDictionary<string, string> assignedNames)
    {
        var inRosterOrder = InRosterOrder(guild.Members, assignedNames).ToList();
        var members = inRosterOrder
            .Select(member => BuildMemberSummary(member, AssignedNameOf(member, assignedNames)))
            .ToList();
        var confirmedLeaderMemberIds = inRosterOrder
            .Where(member => GuildClaimEvaluator.IsLeader(member.Role)
                && GuildClaimEvaluator.StateOf(member) == GuildClaimState.Verified)
            .Select(member => member.Id.Value)
            .ToList();

        var callerState = GuildClaimEvaluator.StateOf(callerMember);
        var canManageMembers = GuildClaimEvaluator.IsLeader(callerMember.Role) && callerState == GuildClaimState.Verified;

        return new RegisteredGuildResponse(
            guild.Id.Value,
            Guid.Parse(guild.TacticusGuildId.Value),
            guild.Tag,
            guild.Name,
            guild.Level,
            guild.LastSyncSucceededAt,
            callerMember.Role,
            callerMember.Role is GuildRole.Leader or GuildRole.CoLeader,
            members,
            ToStatus(callerState) ?? GuildClaimStatus.Pending,
            canManageMembers,
            canManageMembers
                ? guild.Members.Count(member => GuildClaimEvaluator.StateOf(member) == GuildClaimState.Pending)
                : 0,
            GuildRaidAccessSettings.Of(guild.RaidSettings ?? GuildRaidSettings.Default),
            GuildRaidAccessPolicy.Effective(callerMember, guild),
            confirmedLeaderMemberIds
        );
    }

    /// <summary>The wire value of a claim state; <see langword="null"/> without a claim.</summary>
    public static GuildClaimStatus? ToStatus(GuildClaimState state) => state switch
    {
        GuildClaimState.Pending => GuildClaimStatus.Pending,
        GuildClaimState.Verified => GuildClaimStatus.Verified,
        GuildClaimState.Rejected => GuildClaimStatus.Rejected,
        _ => null,
    };

    /// <summary>The names leaders gave the guild's players, keyed as <see cref="Build"/> expects.</summary>
    public static async Task<IReadOnlyDictionary<string, string>> LoadAssignedNamesAsync(
        PlannerDbContext db, GuildId guildId, CancellationToken ct)
    {
        var named = await db.GuildPlayers.AsNoTracking()
            .Where(player => player.GuildId == guildId && player.AssignedName != null)
            .Select(player => new { player.TacticusUserIdHash, player.AssignedName })
            .ToListAsync(ct);
        return named.ToDictionary(player => GuildClaimEvaluator.Key(player.TacticusUserIdHash), player => player.AssignedName!);
    }

    /// <summary>
    /// The order the Guild page lists members in: the Tacticus guild response's, as of the last sync, then by role
    /// and the label shown for rows saved before positions were (all 0 until the next sync).
    /// </summary>
    public static IOrderedEnumerable<GuildMember> InRosterOrder(
        IEnumerable<GuildMember> members, IReadOnlyDictionary<string, string> assignedNames) =>
        members.OrderBy(member => member.RosterPosition)
            .ThenBy(RoleRank)
            .ThenBy(member => DisplayLabel(member, AssignedNameOf(member, assignedNames)), StringComparer.OrdinalIgnoreCase);

    private static string? AssignedNameOf(GuildMember member, IReadOnlyDictionary<string, string> assignedNames) =>
        member.TacticusUserIdHash is { } hash ? assignedNames.GetValueOrDefault(GuildClaimEvaluator.Key(hash)) : null;

    private static GuildMemberSummary BuildMemberSummary(GuildMember member, string? assignedName)
    {
        var maskedUserId = SecretMasker.Mask(member.TacticusUserId.Value) ?? string.Empty;

        return new GuildMemberSummary(
            member.Id.Value,
            maskedUserId,
            member.LinkedPlayerName,
            member.ProfileId is not null,
            member.Role,
            member.Level,
            member.LastActiveInGameOn,
            member.LastActiveInPlannerOn,
            DisplayLabel(member, assignedName),
            assignedName
        );
    }

    /// <summary>A leader's name for the player first, then the linked account's player name, then the masked id.</summary>
    private static string DisplayLabel(GuildMember member, string? assignedName)
    {
        return assignedName
            ?? member.LinkedPlayerName
            ?? SecretMasker.Mask(member.TacticusUserId.Value)
            ?? string.Empty;
    }

    // Leader, Co-Leader, Officer, Member — per the Guild Phase 1 spec's member-ordering rule.
    private static int RoleRank(GuildMember member)
    {
        return member.Role switch
        {
            GuildRole.Leader => 0,
            GuildRole.CoLeader => 1,
            GuildRole.Officer => 2,
            GuildRole.Member => 3,
            _ => 4,
        };
    }
}

/// <param name="ConfirmedLeaderMemberIds">
/// The <see cref="GuildMemberSummary.GuildMemberId"/>s of the Leader and Co-Leaders whose claims are verified, in roster
/// order: who can confirm a pending caller. Empty while the guild has no verified leader.
/// </param>
public sealed record RegisteredGuildResponse(
    Guid GuildId,
    Guid TacticusGuildId,
    string Tag,
    string Name,
    int Level,
    DateTimeOffset? LastSyncSucceededAt,
    GuildRole CallerRole,
    bool CanSynchronize,
    IReadOnlyList<GuildMemberSummary> Members,
    GuildClaimStatus CallerClaimState,
    bool CanManageMembers,
    int PendingClaimCount,
    GuildRaidAccessSettings RaidAccess,
    GuildRaidAccess CallerRaidAccess,
    IReadOnlyList<Guid> ConfirmedLeaderMemberIds
);

/// <summary>Where a guild member's claim stands (<c>guild-member-verification</c>).</summary>
public enum GuildClaimStatus
{
    [JsonStringEnumMemberName("pending")] Pending,
    [JsonStringEnumMemberName("verified")] Verified,
    [JsonStringEnumMemberName("rejected")] Rejected,
}

public sealed record GuildMemberSummary(
    Guid GuildMemberId,
    string MaskedTacticusUserId,
    string? LinkedPlayerName,
    bool IsLinked,
    GuildRole Role,
    int Level,
    long? LastActiveInGameOn,
    DateTimeOffset? LastActiveInPlannerOn,
    string DisplayLabel,
    string? AssignedName
);
