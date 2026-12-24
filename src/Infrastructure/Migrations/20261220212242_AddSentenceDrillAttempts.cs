using System;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSentenceDrillAttempts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SentenceDrillAttempts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    TaskType = table.Column<int>(type: "integer", nullable: false),
                    Language = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Word = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Translation = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    RuleCode = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    TaskText = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    Answer = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Verdict = table.Column<int>(type: "integer", nullable: true),
                    Feedback = table.Column<JsonDocument>(type: "jsonb", nullable: true),
                    AiUsageId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SentenceDrillAttempts", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SentenceDrillAttempts_UserId_CreatedAt",
                table: "SentenceDrillAttempts",
                columns: new[] { "UserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SentenceDrillAttempts_UserId_Status_CompletedAt",
                table: "SentenceDrillAttempts",
                columns: new[] { "UserId", "Status", "CompletedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SentenceDrillAttempts");
        }
    }
}
