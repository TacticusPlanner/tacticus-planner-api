using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TacticusPlanner.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGuildRaidPrivacy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "show_names",
                table: "guild_raid_settings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "team_minimum_players",
                table: "guild_raid_settings",
                type: "integer",
                nullable: false,
                defaultValueSql: "3");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "show_names",
                table: "guild_raid_settings");

            migrationBuilder.DropColumn(
                name: "team_minimum_players",
                table: "guild_raid_settings");
        }
    }
}
