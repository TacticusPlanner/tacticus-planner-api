using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TacticusPlanner.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddUserGuildRaidTokensView : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Intentionally empty: this migration only records a model change in PlannerDbContextModelSnapshot.
            // It adds GuildRaidTokensGradient (bool), GuildRaidTokensFullSpendAt and GuildRaidTokensWarnBelow (int?)
            // inside the settings jsonb column of user_settings, which needs no DDL. Rows written before it have no
            // such keys and read as thresholds with the guild's bands; the player's next save writes them.
            // To remove the properties: delete them from UserSettingsData and add a new migration (it is empty too).
            // Stored rows keep the keys until their settings are next rewritten; EF ignores them on read.
            // Do not delete this migration once it has run in production.
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Intentionally empty: Up has no DDL to undo (see Up). Rolling back leaves the GuildRaidTokens* keys in
            // stored settings JSON, which the previous model ignores on read.
        }
    }
}
