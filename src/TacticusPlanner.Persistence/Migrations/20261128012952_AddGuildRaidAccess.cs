using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TacticusPlanner.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGuildRaidAccess : Migration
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
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "raid_access_member",
                table: "guilds");

            migrationBuilder.DropColumn(
                name: "raid_access_officer",
                table: "guilds");
        }
    }
}
