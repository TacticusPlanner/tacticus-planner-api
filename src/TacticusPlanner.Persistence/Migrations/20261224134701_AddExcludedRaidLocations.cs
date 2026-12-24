using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TacticusPlanner.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddExcludedRaidLocations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Intentionally empty: this migration only records a model change in PlannerDbContextModelSnapshot.
            // It adds the string list UserSettingsData.ExcludedRaidLocations inside the settings jsonb column of
            // user_settings, which needs no DDL. Rows written before it have no such key and read as null: every
            // raid location is allowed.
            // To remove the property: delete it from UserSettingsData and add a new migration (it is empty too).
            // Stored rows keep the key until their settings are next rewritten; EF ignores it on read.
            // Do not delete this migration once it has run in production.
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Intentionally empty: Up has no DDL to undo (see Up). Rolling back leaves the ExcludedRaidLocations key in
            // stored settings JSON, which the previous model ignores on read.
        }
    }
}
