using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TacticusPlanner.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGuildWarLinkSync : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "game_war_id",
                table: "guild_wars",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "sync",
                table: "guild_wars",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "lineup_from_sync",
                table: "guild_war_attacks",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "source_key",
                table: "guild_war_attacks",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ux_guild_wars_profile_id_game_war_id",
                table: "guild_wars",
                columns: new[] { "profile_id", "game_war_id" },
                unique: true,
                filter: "game_war_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_guild_war_attacks_war_id_source_key",
                table: "guild_war_attacks",
                columns: new[] { "war_id", "source_key" },
                unique: true,
                filter: "source_key IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_guild_wars_profile_id_game_war_id",
                table: "guild_wars");

            migrationBuilder.DropIndex(
                name: "ux_guild_war_attacks_war_id_source_key",
                table: "guild_war_attacks");

            migrationBuilder.DropColumn(
                name: "game_war_id",
                table: "guild_wars");

            migrationBuilder.DropColumn(
                name: "sync",
                table: "guild_wars");

            migrationBuilder.DropColumn(
                name: "lineup_from_sync",
                table: "guild_war_attacks");

            migrationBuilder.DropColumn(
                name: "source_key",
                table: "guild_war_attacks");
        }
    }
}
