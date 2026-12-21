using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TacticusPlanner.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGuildRaidSeasonHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int[]>(
                name: "raid_seasons_served",
                table: "guilds",
                type: "integer[]",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "history_floor",
                table: "guild_raid_sync_states",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "history_miss_count",
                table: "guild_raid_sync_states",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "history_miss_season",
                table: "guild_raid_sync_states",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "detail",
                table: "guild_raid_seasons",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "Full");

            migrationBuilder.AddColumn<string>(
                name: "source",
                table: "guild_raid_seasons",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "Observed");

            migrationBuilder.AddColumn<string>(
                name: "summary_loops",
                table: "guild_raid_seasons",
                type: "jsonb",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "guild_raid_season_summaries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    guild_raid_season_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tacticus_user_id_hash = table.Column<byte[]>(type: "bytea", maxLength: 32, nullable: false),
                    tacticus_user_id_suffix = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                    difficulty = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    set = table.Column<int>(type: "integer", nullable: false),
                    encounter_index = table.Column<int>(type: "integer", nullable: false),
                    encounter_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    unit_set_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    boss_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    damage_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    is_kill = table.Column<bool>(type: "boolean", nullable: false),
                    hits = table.Column<int>(type: "integer", nullable: false),
                    damage = table.Column<long>(type: "bigint", nullable: false),
                    max_damage = table.Column<int>(type: "integer", nullable: false),
                    best_team = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_guild_raid_season_summaries", x => x.id);
                    table.ForeignKey(
                        name: "fk_guild_raid_season_summaries_guild_raid_seasons_guild_raid_s",
                        column: x => x.guild_raid_season_id,
                        principalTable: "guild_raid_seasons",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_guild_raid_season_summaries_guild_raid_season_id",
                table: "guild_raid_season_summaries",
                column: "guild_raid_season_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "guild_raid_season_summaries");

            migrationBuilder.DropColumn(
                name: "raid_seasons_served",
                table: "guilds");

            migrationBuilder.DropColumn(
                name: "history_floor",
                table: "guild_raid_sync_states");

            migrationBuilder.DropColumn(
                name: "history_miss_count",
                table: "guild_raid_sync_states");

            migrationBuilder.DropColumn(
                name: "history_miss_season",
                table: "guild_raid_sync_states");

            migrationBuilder.DropColumn(
                name: "detail",
                table: "guild_raid_seasons");

            migrationBuilder.DropColumn(
                name: "source",
                table: "guild_raid_seasons");

            migrationBuilder.DropColumn(
                name: "summary_loops",
                table: "guild_raid_seasons");
        }
    }
}
