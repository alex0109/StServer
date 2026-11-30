using System;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StServer.Migrations
{
    /// <inheritdoc />
    public partial class Essays : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EssayPrompts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SeedKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Title = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Text = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Language = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    Level = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    TaskType = table.Column<int>(type: "integer", nullable: false),
                    Format = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    MinWords = table.Column<int>(type: "integer", nullable: true),
                    MaxWords = table.Column<int>(type: "integer", nullable: true),
                    TimeLimitMinutes = table.Column<int>(type: "integer", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EssayPrompts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Essays",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    MaterialId = table.Column<Guid>(type: "uuid", nullable: true),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Language = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    Level = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                    TaskType = table.Column<int>(type: "integer", nullable: false),
                    Format = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    Task = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    PromptId = table.Column<Guid>(type: "uuid", nullable: true),
                    MinWords = table.Column<int>(type: "integer", nullable: true),
                    MaxWords = table.Column<int>(type: "integer", nullable: true),
                    TimeLimitMinutes = table.Column<int>(type: "integer", nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    LegacyNoteId = table.Column<Guid>(type: "uuid", nullable: true),
                    LegacyNoteUpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Essays", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Essays_EssayPrompts_PromptId",
                        column: x => x.PromptId,
                        principalTable: "EssayPrompts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Essays_Materials_MaterialId",
                        column: x => x.MaterialId,
                        principalTable: "Materials",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "EssayDrafts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EssayId = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionNumber = table.Column<int>(type: "integer", nullable: false),
                    Text = table.Column<string>(type: "text", nullable: false),
                    WordCount = table.Column<int>(type: "integer", nullable: false),
                    TextHash = table.Column<string>(type: "text", nullable: true),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    SubmittedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EssayDrafts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EssayDrafts_Essays_EssayId",
                        column: x => x.EssayId,
                        principalTable: "Essays",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "EssayReviews",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DraftId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    RejectReason = table.Column<int>(type: "integer", nullable: true),
                    Format = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    FeedbackLanguage = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    Criteria = table.Column<JsonDocument>(type: "jsonb", nullable: true),
                    OverallScore = table.Column<int>(type: "integer", nullable: true),
                    ExamResult = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    Strengths = table.Column<JsonDocument>(type: "jsonb", nullable: true),
                    Improvements = table.Column<JsonDocument>(type: "jsonb", nullable: true),
                    IsTextTruncated = table.Column<bool>(type: "boolean", nullable: false),
                    Provider = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Model = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    PromptVersion = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    RubricVersion = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    TaxonomyVersion = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    InputTokens = table.Column<int>(type: "integer", nullable: false),
                    OutputTokens = table.Column<int>(type: "integer", nullable: false),
                    AiUsageId = table.Column<Guid>(type: "uuid", nullable: true),
                    IsLegacy = table.Column<bool>(type: "boolean", nullable: false),
                    IsOutdated = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EssayReviews", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EssayReviews_EssayDrafts_DraftId",
                        column: x => x.DraftId,
                        principalTable: "EssayDrafts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "EssayCorrections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ReviewId = table.Column<Guid>(type: "uuid", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    StartOffset = table.Column<int>(type: "integer", nullable: true),
                    EndOffset = table.Column<int>(type: "integer", nullable: true),
                    OriginalText = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    SuggestedText = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Category = table.Column<int>(type: "integer", nullable: false),
                    RuleCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Explanation = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    Severity = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EssayCorrections", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EssayCorrections_EssayReviews_ReviewId",
                        column: x => x.ReviewId,
                        principalTable: "EssayReviews",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EssayCorrections_ReviewId_Position",
                table: "EssayCorrections",
                columns: new[] { "ReviewId", "Position" });

            migrationBuilder.CreateIndex(
                name: "IX_EssayDrafts_EssayId_VersionNumber",
                table: "EssayDrafts",
                columns: new[] { "EssayId", "VersionNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EssayPrompts_Language_Level_TaskType_IsActive",
                table: "EssayPrompts",
                columns: new[] { "Language", "Level", "TaskType", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_EssayPrompts_SeedKey",
                table: "EssayPrompts",
                column: "SeedKey",
                unique: true,
                filter: "\"SeedKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_EssayReviews_OneLivePerDraft",
                table: "EssayReviews",
                column: "DraftId",
                unique: true,
                filter: "\"Status\" IN (0, 1)");

            migrationBuilder.CreateIndex(
                name: "IX_EssayReviews_UserId_CreatedAt",
                table: "EssayReviews",
                columns: new[] { "UserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Essays_LegacyNoteId",
                table: "Essays",
                column: "LegacyNoteId",
                unique: true,
                filter: "\"LegacyNoteId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Essays_MaterialId",
                table: "Essays",
                column: "MaterialId");

            migrationBuilder.CreateIndex(
                name: "IX_Essays_PromptId",
                table: "Essays",
                column: "PromptId");

            migrationBuilder.CreateIndex(
                name: "IX_Essays_UserId_Language",
                table: "Essays",
                columns: new[] { "UserId", "Language" });

            migrationBuilder.CreateIndex(
                name: "IX_Essays_UserId_UpdatedAt",
                table: "Essays",
                columns: new[] { "UserId", "UpdatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EssayCorrections");

            migrationBuilder.DropTable(
                name: "EssayReviews");

            migrationBuilder.DropTable(
                name: "EssayDrafts");

            migrationBuilder.DropTable(
                name: "Essays");

            migrationBuilder.DropTable(
                name: "EssayPrompts");
        }
    }
}
