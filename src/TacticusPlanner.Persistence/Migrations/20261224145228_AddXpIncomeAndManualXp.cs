using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TacticusPlanner.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddXpIncomeAndManualXp : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Intentionally empty: this migration only records model changes in PlannerDbContextModelSnapshot, all inside
            // existing jsonb columns, which need no DDL:
            // - user_settings.settings: UserSettingsData.XpPerDay and UserSettingsData.XpIncomeCalculator. Rows written
            //   before them have no such keys and read as null: the player's XP income is not known.
            // - goals.config: GoalConfig.ManualXp. Goals written before it read as false: their levels use XP books.
            // To remove a property: delete it from its class and add a new migration (it is empty too). Stored rows keep
            // the key until they are next rewritten; EF ignores it on read.
            // Do not delete this migration once it has run in production.
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Intentionally empty: Up has no DDL to undo (see Up). Rolling back leaves the keys in stored JSON, which the
            // previous model ignores on read.
        }
    }
}
