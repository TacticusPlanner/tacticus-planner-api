using TacticusPlanner.Domain.ConnectedApps;
using TacticusPlanner.Domain.EventShops;
using TacticusPlanner.Domain.Goals;
using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.Guilds;
using TacticusPlanner.Domain.GuildWars;
using TacticusPlanner.Domain.LegendaryEvents;
using TacticusPlanner.Domain.PlayerData;
using TacticusPlanner.Domain.Profiles;
using TacticusPlanner.Domain.Projects;
using TacticusPlanner.Domain.RosterSnapshots;
using TacticusPlanner.Domain.ShareLinks;
using TacticusPlanner.Domain.Teams;
using Vogen;

namespace TacticusPlanner.Persistence;

// GoalId/ProjectId were simply never added here when those value objects were introduced — that (not a
// genuine Vogen limitation) is why GoalConfiguration/ProjectConfiguration/ProjectGoalConfiguration/
// ProfileConfiguration previously carried hand-written .HasConversion(id => id.Value, value => X.From(value))
// blocks instead of .HasVogenConversion() for them (see https://stevedunn.github.io/Vogen/efcoreintegrationhowto.html
// for how this marker class feeds Vogen's source generator + RegisterAllInVogenEfCoreConverters()).
[EfCoreConverter<ProfileId>]
[EfCoreConverter<GuildId>]
[EfCoreConverter<GuildMemberId>]
[EfCoreConverter<GuildPlayerId>]
[EfCoreConverter<GuildRaidSeasonId>]
[EfCoreConverter<GuildRaidAttackId>]
[EfCoreConverter<TacticusUserId>]
[EfCoreConverter<TacticusGuildId>]
[EfCoreConverter<CampaignId>]
[EfCoreConverter<UnitId>]
[EfCoreConverter<GoalId>]
[EfCoreConverter<ProjectId>]
[EfCoreConverter<LegendaryEventPlanId>]
[EfCoreConverter<LegendaryEventTeamId>]
[EfCoreConverter<LegendaryEventRunRecordId>]
[EfCoreConverter<PersonalRosterSnapshotId>]
[EfCoreConverter<ShareLinkId>]
[EfCoreConverter<AppConnectionId>]
[EfCoreConverter<EventShopPlanId>]
[EfCoreConverter<TeamId>]
[EfCoreConverter<GuildWarId>]
[EfCoreConverter<GuildWarAttackId>]
internal sealed partial class VogenEfCoreConverters;
