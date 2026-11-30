using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TacticusPlanner.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGuildWarAttackLinksAndPositions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "grid_column",
                table: "guild_war_attacks",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "grid_row",
                table: "guild_war_attacks",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "previous_attack_id",
                table: "guild_war_attacks",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_guild_war_attacks_previous_attack_id",
                table: "guild_war_attacks",
                column: "previous_attack_id");

            migrationBuilder.AddForeignKey(
                name: "fk_guild_war_attacks_guild_war_attacks_previous_attack_id",
                table: "guild_war_attacks",
                column: "previous_attack_id",
                principalTable: "guild_war_attacks",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            // Enemy buffs gain a count (how many zones the buff comes from): each stored buff id becomes one buff at
            // count 1, the same buffs the attack showed before.
            migrationBuilder.Sql(
                """
                UPDATE guild_war_attacks
                SET enemy = (enemy - 'BuffIds') || jsonb_build_object(
                    'Buffs',
                    COALESCE(
                        (SELECT jsonb_agg(jsonb_build_object('Id', buff.id, 'Count', 1) ORDER BY buff.ordinal)
                         FROM jsonb_array_elements_text(enemy -> 'BuffIds') WITH ORDINALITY AS buff(id, ordinal)),
                        '[]'::jsonb))
                WHERE enemy IS NOT NULL AND jsonb_typeof(enemy) = 'object';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Back to buff ids only: the counts are dropped.
            migrationBuilder.Sql(
                """
                UPDATE guild_war_attacks
                SET enemy = (enemy - 'Buffs') || jsonb_build_object(
                    'BuffIds',
                    COALESCE(
                        (SELECT jsonb_agg(buff.value ->> 'Id' ORDER BY buff.ordinal)
                         FROM jsonb_array_elements(enemy -> 'Buffs') WITH ORDINALITY AS buff(value, ordinal)),
                        '[]'::jsonb))
                WHERE enemy IS NOT NULL AND jsonb_typeof(enemy) = 'object';
                """);

            migrationBuilder.DropForeignKey(
                name: "fk_guild_war_attacks_guild_war_attacks_previous_attack_id",
                table: "guild_war_attacks");

            migrationBuilder.DropIndex(
                name: "ix_guild_war_attacks_previous_attack_id",
                table: "guild_war_attacks");

            migrationBuilder.DropColumn(
                name: "grid_column",
                table: "guild_war_attacks");

            migrationBuilder.DropColumn(
                name: "grid_row",
                table: "guild_war_attacks");

            migrationBuilder.DropColumn(
                name: "previous_attack_id",
                table: "guild_war_attacks");
        }
    }
}
