using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TacticusPlanner.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGuildRaidHiddenPages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<List<string>>(
                name: "hidden_pages_members",
                table: "guild_raid_settings",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{Overview}'");

            migrationBuilder.AddColumn<List<string>>(
                name: "hidden_pages_officers",
                table: "guild_raid_settings",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "hidden_pages_members",
                table: "guild_raid_settings");

            migrationBuilder.DropColumn(
                name: "hidden_pages_officers",
                table: "guild_raid_settings");
        }
    }
}
