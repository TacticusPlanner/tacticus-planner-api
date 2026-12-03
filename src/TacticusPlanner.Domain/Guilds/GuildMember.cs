using System.Linq.Expressions;
using TacticusPlanner.Domain.Common;
using TacticusPlanner.Domain.Profiles;

namespace TacticusPlanner.Domain.Guilds;

/// <summary>
/// One upstream guild-roster row, kept in sync with the authoritative Tacticus guild response. Rows for
/// members absent from the latest successful synchronization are deleted, not retained — see the Guild
/// Phase 1 spec's failure/consistency rules.
/// </summary>
public class GuildMember : BaseEntity<GuildMemberId>, IRevisionedEntity
{
    public long Revision { get; set; }

    public GuildId GuildId { get; set; }

    /// <summary>The upstream Tacticus user id, encrypted at rest. Stored as the canonical Guid string so
    /// it can go through the same persistence encryption converter as the other encrypted
    /// columns; <see cref="TacticusUserIdHash"/> provides uniqueness/lookup without decrypting it. Always
    /// masked before it leaves the server in any API response — see <c>SecretMasker</c> in the API
    /// project.</summary>
    public required TacticusUserId TacticusUserId { get; set; }

    /// <summary>HMAC hash of <see cref="TacticusUserId"/>, computed with the same keyed hash service as
    /// <c>Profile.TacticusUserIdHash</c>, so the two can be matched without decrypting either side.</summary>
    public TacticusUserIdHash? TacticusUserIdHash { get; set; }

    /// <summary>The Planner profile this member is linked to, re-evaluated on every synchronization. Null
    /// when no configured profile matches this member's Tacticus user id yet.</summary>
    public ProfileId? ProfileId { get; set; }

    public GuildRole Role { get; set; }

    public int Level { get; set; }

    /// <summary>The upstream Tacticus API's per-member <c>lastActivityOn</c> — last active in the game
    /// itself, not Planner.</summary>
    public long? LastActiveInGameOn { get; set; }

    /// <summary>The linked profile's <c>Profile.LastSeenAt</c> at sync time — last active in
    /// Tacticus Planner. Null when unlinked, or when the linked profile has never made an authenticated
    /// request.</summary>
    public DateTimeOffset? LastActiveInPlannerOn { get; set; }

    /// <summary>Display name resolved at sync time from the linked profile's player-data snapshot name,
    /// falling back to the profile's display name. Null when unlinked — the upstream guild response does
    /// not contain member names, so an unlinked member has no name to show. Kept separate from the future
    /// member-name override field (not implemented in Phase 1).</summary>
    public string? LinkedPlayerName { get; set; }

    public DateTimeOffset LastSyncedAt { get; set; }

    /// <summary>The member's 0-based place in the Tacticus guild response of the last sync, which the Guild page
    /// lists members in. 0 for every member until a sync after this field was added.</summary>
    public int RosterPosition { get; set; }

    /// <summary>The profile whose claim on this member is verified. The claim counts as verified only while it equals
    /// <see cref="ProfileId"/>, so any path that changes or severs the link ends verification at once.</summary>
    public ProfileId? VerifiedProfileId { get; set; }

    /// <summary>The one definition of a verified claim (<see cref="VerifiedProfileId"/> equals the linked
    /// <see cref="ProfileId"/>), for queries. In memory, use <see cref="IsVerified"/>.</summary>
    public static readonly Expression<Func<GuildMember, bool>> Verified =
        member => member.ProfileId != null && member.VerifiedProfileId == member.ProfileId;

    private static readonly Func<GuildMember, bool> VerifiedCheck = Verified.Compile();

    public GuildClaimVerificationMethod? VerificationMethod { get; set; }

    public DateTimeOffset? VerifiedAt { get; set; }

    /// <summary>The profile whose claim on this member a leader rejected; rejected only while it equals
    /// <see cref="ProfileId"/>.</summary>
    public ProfileId? RejectedProfileId { get; set; }

    /// <summary>Whether the claim on this member is verified; see <see cref="Verified"/>.</summary>
    public bool IsVerified() => VerifiedCheck(this);

    public virtual Guild? Guild { get; set; }

    public virtual Profile? Profile { get; set; }
}
