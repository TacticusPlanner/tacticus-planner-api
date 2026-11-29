using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TacticusPlanner.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGuildRaidSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "guild_raid_modifiers",
                columns: table => new
                {
                    guild_id = table.Column<Guid>(type: "uuid", nullable: false),
                    season_number = table.Column<int>(type: "integer", nullable: false),
                    difficulty = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    set = table.Column<int>(type: "integer", nullable: false),
                    encounter_index = table.Column<int>(type: "integer", nullable: false),
                    text = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_guild_raid_modifiers", x => new { x.guild_id, x.season_number, x.difficulty, x.set, x.encounter_index });
                    table.ForeignKey(
                        name: "fk_guild_raid_modifiers_guilds_guild_id",
                        column: x => x.guild_id,
                        principalTable: "guilds",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "guild_raid_settings",
                columns: table => new
                {
                    guild_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false),
                    first_page_leaders = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    first_page_members = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    filter_bosses = table.Column<string>(type: "jsonb", nullable: true),
                    filter_encounters = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    filter_damage = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    filter_kills = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    updated_by_player_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_guild_raid_settings", x => x.guild_id);
                    table.ForeignKey(
                        name: "fk_guild_raid_settings_guild_players_updated_by_player_id",
                        column: x => x.updated_by_player_id,
                        principalTable: "guild_players",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_guild_raid_settings_guilds_guild_id",
                        column: x => x.guild_id,
                        principalTable: "guilds",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_guild_raid_settings_updated_by_player_id",
                table: "guild_raid_settings",
                column: "updated_by_player_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "guild_raid_modifiers");

            migrationBuilder.DropTable(
                name: "guild_raid_settings");
        }
    }
}
