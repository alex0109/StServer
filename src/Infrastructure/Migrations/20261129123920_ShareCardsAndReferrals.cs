using System;
using System.Collections.Generic;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StServer.Migrations
{
    /// <inheritdoc />
    public partial class ShareCardsAndReferrals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ReferralCode",
                table: "UserProfiles",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReferredAt",
                table: "UserProfiles",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReferredByUserId",
                table: "UserProfiles",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ShareCards",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PublicSlug = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Template = table.Column<int>(type: "integer", nullable: false),
                    MaterialIds = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    VisibleMetrics = table.Column<int[]>(type: "integer[]", nullable: false),
                    ShowDisplayName = table.Column<bool>(type: "boolean", nullable: false),
                    HideExactNumbers = table.Column<bool>(type: "boolean", nullable: false),
                    Snapshot = table.Column<JsonDocument>(type: "jsonb", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RevokedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShareCards", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_UserProfiles_ReferralCode",
                table: "UserProfiles",
                column: "ReferralCode",
                unique: true,
                filter: "\"ReferralCode\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_UserProfiles_ReferredByUserId",
                table: "UserProfiles",
                column: "ReferredByUserId",
                filter: "\"ReferredByUserId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ShareCards_PublicSlug",
                table: "ShareCards",
                column: "PublicSlug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ShareCards_UserId_CreatedAt",
                table: "ShareCards",
                columns: new[] { "UserId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ShareCards");

            migrationBuilder.DropIndex(
                name: "IX_UserProfiles_ReferralCode",
                table: "UserProfiles");

            migrationBuilder.DropIndex(
                name: "IX_UserProfiles_ReferredByUserId",
                table: "UserProfiles");

            migrationBuilder.DropColumn(
                name: "ReferralCode",
                table: "UserProfiles");

            migrationBuilder.DropColumn(
                name: "ReferredAt",
                table: "UserProfiles");

            migrationBuilder.DropColumn(
                name: "ReferredByUserId",
                table: "UserProfiles");
        }
    }
}
