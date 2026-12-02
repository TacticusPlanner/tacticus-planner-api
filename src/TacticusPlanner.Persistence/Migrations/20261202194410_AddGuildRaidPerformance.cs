using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TacticusPlanner.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGuildRaidPerformance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "raid_access_member",
                table: "guilds",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "OwnAndAggregates");

            migrationBuilder.AddColumn<string>(
                name: "raid_access_officer",
                table: "guilds",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "WholeGuild");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ended_season_attempted_at",
                table: "guild_raid_sync_states",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ended_season_not_found_count",
                table: "guild_raid_sync_states",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "ended_season_number",
                table: "guild_raid_sync_states",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "finalized_at",
                table: "guild_raid_seasons",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "progression_index",
                table: "guild_raid_attacks",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<string>(
                name: "tacticus_user_id_suffix",
                table: "guild_raid_attacks",
                type: "character varying(4)",
                maxLength: 4,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "rejected_profile_id",
                table: "guild_members",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "roster_position",
                table: "guild_members",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "verification_method",
                table: "guild_members",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "verified_at",
                table: "guild_members",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "verified_profile_id",
                table: "guild_members",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "guild_players",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false),
                    guild_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tacticus_user_id_hash = table.Column<byte[]>(type: "bytea", maxLength: 32, nullable: false),
                    tacticus_user_id_suffix = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                    assigned_name = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_guild_players", x => x.id);
                    table.ForeignKey(
                        name: "fk_guild_players_guilds_guild_id",
                        column: x => x.guild_id,
                        principalTable: "guilds",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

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
                    hidden_pages_officers = table.Column<List<string>>(type: "text[]", nullable: false, defaultValueSql: "'{}'"),
                    hidden_pages_members = table.Column<List<string>>(type: "text[]", nullable: false, defaultValueSql: "'{Overview}'"),
                    team_minimum_players = table.Column<int>(type: "integer", nullable: false, defaultValueSql: "3"),
                    show_names = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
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
                name: "ix_guild_players_guild_id_tacticus_user_id_hash",
                table: "guild_players",
                columns: new[] { "guild_id", "tacticus_user_id_hash" },
                unique: true);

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

            migrationBuilder.DropTable(
                name: "guild_players");

            migrationBuilder.DropColumn(
                name: "raid_access_member",
                table: "guilds");

            migrationBuilder.DropColumn(
                name: "raid_access_officer",
                table: "guilds");

            migrationBuilder.DropColumn(
                name: "ended_season_attempted_at",
                table: "guild_raid_sync_states");

            migrationBuilder.DropColumn(
                name: "ended_season_not_found_count",
                table: "guild_raid_sync_states");

            migrationBuilder.DropColumn(
                name: "ended_season_number",
                table: "guild_raid_sync_states");

            migrationBuilder.DropColumn(
                name: "finalized_at",
                table: "guild_raid_seasons");

            migrationBuilder.DropColumn(
                name: "tacticus_user_id_suffix",
                table: "guild_raid_attacks");

            migrationBuilder.DropColumn(
                name: "rejected_profile_id",
                table: "guild_members");

            migrationBuilder.DropColumn(
                name: "roster_position",
                table: "guild_members");

            migrationBuilder.DropColumn(
                name: "verification_method",
                table: "guild_members");

            migrationBuilder.DropColumn(
                name: "verified_at",
                table: "guild_members");

            migrationBuilder.DropColumn(
                name: "verified_profile_id",
                table: "guild_members");

            migrationBuilder.AlterColumn<int>(
                name: "progression_index",
                table: "guild_raid_attacks",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);
        }
    }
}
