using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RpgGame.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddBattleReports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PresetId",
                table: "Encounters",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SetupHash",
                table: "Encounters",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "BattleReports",
                columns: table => new
                {
                    EncounterId = table.Column<Guid>(type: "uuid", nullable: false),
                    WinningSide = table.Column<string>(type: "text", nullable: false),
                    Rounds = table.Column<int>(type: "integer", nullable: false),
                    StatsVersion = table.Column<int>(type: "integer", nullable: false),
                    Totals = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BattleReports", x => x.EncounterId);
                    table.ForeignKey(
                        name: "FK_BattleReports_Encounters_EncounterId",
                        column: x => x.EncounterId,
                        principalTable: "Encounters",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "EncounterRoundStats",
                columns: table => new
                {
                    EncounterId = table.Column<Guid>(type: "uuid", nullable: false),
                    RoundNumber = table.Column<int>(type: "integer", nullable: false),
                    Stats = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EncounterRoundStats", x => new { x.EncounterId, x.RoundNumber });
                    table.ForeignKey(
                        name: "FK_EncounterRoundStats_Encounters_EncounterId",
                        column: x => x.EncounterId,
                        principalTable: "Encounters",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BattleReports");

            migrationBuilder.DropTable(
                name: "EncounterRoundStats");

            migrationBuilder.DropColumn(
                name: "PresetId",
                table: "Encounters");

            migrationBuilder.DropColumn(
                name: "SetupHash",
                table: "Encounters");
        }
    }
}
