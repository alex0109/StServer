using System;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StServer.Migrations
{
    /// <inheritdoc />
    public partial class MaterialActivityLog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MaterialActivityEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    MaterialId = table.Column<Guid>(type: "uuid", nullable: false),
                    Type = table.Column<int>(type: "integer", nullable: false),
                    OccurredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Payload = table.Column<JsonDocument>(type: "jsonb", nullable: true),
                    DedupeKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    IsBackfilled = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MaterialActivityEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MaterialActivityEvents_Materials_MaterialId",
                        column: x => x.MaterialId,
                        principalTable: "Materials",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MaterialActivityEvents_DedupeKey",
                table: "MaterialActivityEvents",
                column: "DedupeKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MaterialActivityEvents_MaterialId_OccurredAt",
                table: "MaterialActivityEvents",
                columns: new[] { "MaterialId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MaterialActivityEvents_UserId_MaterialId_OccurredAt",
                table: "MaterialActivityEvents",
                columns: new[] { "UserId", "MaterialId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MaterialActivityEvents_UserId_OccurredAt",
                table: "MaterialActivityEvents",
                columns: new[] { "UserId", "OccurredAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MaterialActivityEvents");
        }
    }
}
