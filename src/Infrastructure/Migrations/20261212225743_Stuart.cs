using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Stuart : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "StuartSecurityEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Category = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Severity = table.Column<int>(type: "integer", nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uuid", nullable: true),
                    Strikes = table.Column<int>(type: "integer", nullable: false),
                    ClosedConversation = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StuartSecurityEvents", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "StuartUserStates",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CooldownUntil = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    BlockedUntil = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    FlaggedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    InitiativesOff = table.Column<bool>(type: "boolean", nullable: false),
                    LastInitiativeAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    InitiativeDismissals = table.Column<int>(type: "integer", nullable: false),
                    InitiativesPausedUntil = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StuartUserStates", x => x.UserId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StuartSecurityEvents_CreatedAt",
                table: "StuartSecurityEvents",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_StuartSecurityEvents_UserId_CreatedAt",
                table: "StuartSecurityEvents",
                columns: new[] { "UserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_StuartUserStates_FlaggedAt",
                table: "StuartUserStates",
                column: "FlaggedAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StuartSecurityEvents");

            migrationBuilder.DropTable(
                name: "StuartUserStates");
        }
    }
}
