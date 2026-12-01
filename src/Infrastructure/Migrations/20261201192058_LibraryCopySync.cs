using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StServer.Migrations
{
    /// <inheritdoc />
    public partial class LibraryCopySync : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "SourceKey",
                table: "Questions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SourceKey",
                table: "Options",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SourceKey",
                table: "Notes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "StaleAt",
                table: "MaterialVideos",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "LockedAt",
                table: "Materials",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SyncSourceGoneAt",
                table: "Materials",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SyncSourceId",
                table: "Materials",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SyncSourceType",
                table: "Materials",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SyncedAt",
                table: "Materials",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SyncedVersion",
                table: "Materials",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "UnlockedAt",
                table: "Materials",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "StaleAt",
                table: "MaterialPodcasts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SourceKey",
                table: "DictionaryEntries",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SourceKey",
                table: "Dictionaries",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Questions_MaterialId_SourceKey",
                table: "Questions",
                columns: new[] { "MaterialId", "SourceKey" },
                unique: true,
                filter: "\"SourceKey\" IS NOT NULL AND \"DeletedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Options_QuestionId_SourceKey",
                table: "Options",
                columns: new[] { "QuestionId", "SourceKey" },
                unique: true,
                filter: "\"SourceKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Notes_MaterialId_SourceKey",
                table: "Notes",
                columns: new[] { "MaterialId", "SourceKey" },
                unique: true,
                filter: "\"SourceKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Materials_SyncSource",
                table: "Materials",
                columns: new[] { "SyncSourceType", "SyncSourceId", "SyncedVersion" },
                filter: "\"LockedAt\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_DictionaryEntries_DictionaryId_SourceKey",
                table: "DictionaryEntries",
                columns: new[] { "DictionaryId", "SourceKey" },
                unique: true,
                filter: "\"SourceKey\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Dictionaries_MaterialId_SourceKey",
                table: "Dictionaries",
                columns: new[] { "MaterialId", "SourceKey" },
                unique: true,
                filter: "\"SourceKey\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Questions_MaterialId_SourceKey",
                table: "Questions");

            migrationBuilder.DropIndex(
                name: "IX_Options_QuestionId_SourceKey",
                table: "Options");

            migrationBuilder.DropIndex(
                name: "IX_Notes_MaterialId_SourceKey",
                table: "Notes");

            migrationBuilder.DropIndex(
                name: "IX_Materials_SyncSource",
                table: "Materials");

            migrationBuilder.DropIndex(
                name: "IX_DictionaryEntries_DictionaryId_SourceKey",
                table: "DictionaryEntries");

            migrationBuilder.DropIndex(
                name: "IX_Dictionaries_MaterialId_SourceKey",
                table: "Dictionaries");

            migrationBuilder.DropColumn(
                name: "SourceKey",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "SourceKey",
                table: "Options");

            migrationBuilder.DropColumn(
                name: "SourceKey",
                table: "Notes");

            migrationBuilder.DropColumn(
                name: "StaleAt",
                table: "MaterialVideos");

            migrationBuilder.DropColumn(
                name: "LockedAt",
                table: "Materials");

            migrationBuilder.DropColumn(
                name: "SyncSourceGoneAt",
                table: "Materials");

            migrationBuilder.DropColumn(
                name: "SyncSourceId",
                table: "Materials");

            migrationBuilder.DropColumn(
                name: "SyncSourceType",
                table: "Materials");

            migrationBuilder.DropColumn(
                name: "SyncedAt",
                table: "Materials");

            migrationBuilder.DropColumn(
                name: "SyncedVersion",
                table: "Materials");

            migrationBuilder.DropColumn(
                name: "UnlockedAt",
                table: "Materials");

            migrationBuilder.DropColumn(
                name: "StaleAt",
                table: "MaterialPodcasts");

            migrationBuilder.DropColumn(
                name: "SourceKey",
                table: "DictionaryEntries");

            migrationBuilder.DropColumn(
                name: "SourceKey",
                table: "Dictionaries");
        }
    }
}
