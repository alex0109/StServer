using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class GroupNudges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Rows from before nudges existed allow them, like a user without a row
            migrationBuilder.AddColumn<bool>(
                name: "AllowNudges",
                table: "UserNotificationSettings",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.CreateTable(
                name: "GroupNudges",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    GroupId = table.Column<Guid>(type: "uuid", nullable: false),
                    FromUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ToUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    LocalDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Phrase = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GroupNudges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GroupNudges_StudyGroups_GroupId",
                        column: x => x.GroupId,
                        principalTable: "StudyGroups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GroupNudges_CreatedAt",
                table: "GroupNudges",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_GroupNudges_FromUserId_ToUserId_LocalDate",
                table: "GroupNudges",
                columns: new[] { "FromUserId", "ToUserId", "LocalDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GroupNudges_GroupId",
                table: "GroupNudges",
                column: "GroupId");

            migrationBuilder.CreateIndex(
                name: "IX_GroupNudges_ToUserId",
                table: "GroupNudges",
                column: "ToUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GroupNudges");

            migrationBuilder.DropColumn(
                name: "AllowNudges",
                table: "UserNotificationSettings");
        }
    }
}
