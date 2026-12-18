using System;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LevelTest : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LanguageLevels",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Language = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    Level = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                    CloserTo = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                    WritingLevel = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                    AttemptId = table.Column<Guid>(type: "uuid", nullable: true),
                    MeasuredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LanguageLevels", x => new { x.UserId, x.Language });
                });

            migrationBuilder.CreateTable(
                name: "LevelTestAttempts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: true),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Language = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    BankVersion = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Seed = table.Column<int>(type: "integer", nullable: false),
                    CurrentItemId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    Answers = table.Column<JsonDocument>(type: "jsonb", nullable: false),
                    Level = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                    CloserTo = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                    Ability = table.Column<double>(type: "double precision", nullable: true),
                    Breakdown = table.Column<JsonDocument>(type: "jsonb", nullable: true),
                    WritingLevel = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                    Writing = table.Column<JsonDocument>(type: "jsonb", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FinishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ClaimedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LevelTestAttempts", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LevelTestAttempts_CreatedAt",
                table: "LevelTestAttempts",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_LevelTestAttempts_UserId_FinishedAt",
                table: "LevelTestAttempts",
                columns: new[] { "UserId", "FinishedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LanguageLevels");

            migrationBuilder.DropTable(
                name: "LevelTestAttempts");
        }
    }
}
