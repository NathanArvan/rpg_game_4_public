using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RpgGame.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class ClassBasedCharacters : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // H2.1 (SPRINT_H2_1 P1): characters become a class at a level. Existing rows get a class from their combat
            // profile (CP11: bruiser → reaver, skirmisher → vanguard, scout → ranger, anything else → vanguard), level 1,
            // no XP, no choices, no injuries and full HP (null); the D&D-era fields go.
            migrationBuilder.DropForeignKey(
                name: "FK_EncounterCombatants_Characters_CharacterId",
                table: "EncounterCombatants");

            migrationBuilder.AddColumn<string>(
                name: "ClassId",
                table: "Characters",
                type: "text",
                nullable: false,
                defaultValue: "vanguard");

            migrationBuilder.AddColumn<int>(
                name: "Xp",
                table: "Characters",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "Choices",
                table: "Characters",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'{}'::jsonb");

            migrationBuilder.AddColumn<int>(
                name: "Injuries",
                table: "Characters",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AlterColumn<int>(
                name: "CurrentHp",
                table: "Characters",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.Sql("""
                UPDATE "Characters" SET
                    "ClassId" = CASE "CombatProfile"
                        WHEN 'bruiser' THEN 'reaver'
                        WHEN 'skirmisher' THEN 'vanguard'
                        WHEN 'scout' THEN 'ranger'
                        ELSE 'vanguard' END,
                    "Level" = 1,
                    "CurrentHp" = NULL;
                """);

            migrationBuilder.DropColumn(
                name: "BaseStats",
                table: "Characters");

            migrationBuilder.DropColumn(
                name: "Class",
                table: "Characters");

            migrationBuilder.DropColumn(
                name: "CombatProfile",
                table: "Characters");

            migrationBuilder.DropColumn(
                name: "MaxHp",
                table: "Characters");

            migrationBuilder.DropColumn(
                name: "Race",
                table: "Characters");

            migrationBuilder.AddForeignKey(
                name: "FK_EncounterCombatants_Characters_CharacterId",
                table: "EncounterCombatants",
                column: "CharacterId",
                principalTable: "Characters",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_EncounterCombatants_Characters_CharacterId",
                table: "EncounterCombatants");

            migrationBuilder.DropColumn(
                name: "Choices",
                table: "Characters");

            migrationBuilder.DropColumn(
                name: "ClassId",
                table: "Characters");

            migrationBuilder.DropColumn(
                name: "Injuries",
                table: "Characters");

            migrationBuilder.DropColumn(
                name: "Xp",
                table: "Characters");

            migrationBuilder.AddColumn<int>(
                name: "MaxHp",
                table: "Characters",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.Sql("""UPDATE "Characters" SET "CurrentHp" = 0 WHERE "CurrentHp" IS NULL;""");

            migrationBuilder.AlterColumn<int>(
                name: "CurrentHp",
                table: "Characters",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BaseStats",
                table: "Characters",
                type: "jsonb",
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.AddColumn<string>(
                name: "Class",
                table: "Characters",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "CombatProfile",
                table: "Characters",
                type: "text",
                nullable: false,
                defaultValue: "skirmisher");

            migrationBuilder.AddColumn<string>(
                name: "Race",
                table: "Characters",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddForeignKey(
                name: "FK_EncounterCombatants_Characters_CharacterId",
                table: "EncounterCombatants",
                column: "CharacterId",
                principalTable: "Characters",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
