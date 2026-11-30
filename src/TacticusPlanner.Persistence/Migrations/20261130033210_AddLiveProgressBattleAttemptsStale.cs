using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TacticusPlanner.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddLiveProgressBattleAttemptsStale : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Intentionally empty: this migration only records a model change in PlannerDbContextModelSnapshot.
            // It adds the bool LiveProgressChunk.BattleAttemptsStale inside the live_progress jsonb column of
            // player_data_snapshots, which needs no DDL. Rows written before it have no such key and read as false;
            // the next sync writes it.
            // To remove the property: delete it from LiveProgressChunk and add a new migration (it is empty too).
            // Stored rows keep the key until their live_progress is next rewritten; EF ignores it on read.
            // Do not delete this migration once it has run in production.
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Intentionally empty: Up has no DDL to undo (see Up). Rolling back leaves the BattleAttemptsStale key in
            // stored live_progress JSON, which the previous model ignores on read.
        }
    }
}
