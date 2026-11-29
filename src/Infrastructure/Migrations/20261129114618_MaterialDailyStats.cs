using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StServer.Migrations
{
    /// <inheritdoc />
    public partial class MaterialDailyStats : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MaterialDailyStats",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    MaterialId = table.Column<Guid>(type: "uuid", nullable: false),
                    LocalDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Events = table.Column<int>(type: "integer", nullable: false),
                    ActiveSeconds = table.Column<int>(type: "integer", nullable: false),
                    Sessions = table.Column<int>(type: "integer", nullable: false),
                    QuestionsAnswered = table.Column<int>(type: "integer", nullable: false),
                    QuestionsCorrect = table.Column<int>(type: "integer", nullable: false),
                    CardsReviewed = table.Column<int>(type: "integer", nullable: false),
                    CardsRemembered = table.Column<int>(type: "integer", nullable: false),
                    WordsAdded = table.Column<int>(type: "integer", nullable: false),
                    WordsLearned = table.Column<int>(type: "integer", nullable: false),
                    EssaysChecked = table.Column<int>(type: "integer", nullable: false),
                    MasteryPercent = table.Column<double>(type: "double precision", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MaterialDailyStats", x => new { x.UserId, x.MaterialId, x.LocalDate });
                    table.ForeignKey(
                        name: "FK_MaterialDailyStats_Materials_MaterialId",
                        column: x => x.MaterialId,
                        principalTable: "Materials",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MaterialActivityEvents_CreatedAt",
                table: "MaterialActivityEvents",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_MaterialDailyStats_MaterialId",
                table: "MaterialDailyStats",
                column: "MaterialId");

            migrationBuilder.CreateIndex(
                name: "IX_MaterialDailyStats_UpdatedAt",
                table: "MaterialDailyStats",
                column: "UpdatedAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MaterialDailyStats");

            migrationBuilder.DropIndex(
                name: "IX_MaterialActivityEvents_CreatedAt",
                table: "MaterialActivityEvents");
        }
    }
}
