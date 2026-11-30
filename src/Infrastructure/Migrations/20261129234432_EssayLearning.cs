using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StServer.Migrations
{
    /// <inheritdoc />
    public partial class EssayLearning : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "SourceCorrectionId",
                table: "Questions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AutoEssayLanguage",
                table: "Materials",
                type: "character varying(8)",
                maxLength: 8,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SourceCorrectionId",
                table: "DictionaryEntries",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Questions_SourceCorrectionId",
                table: "Questions",
                column: "SourceCorrectionId",
                filter: "\"SourceCorrectionId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Materials_UserId_AutoEssayLanguage",
                table: "Materials",
                columns: new[] { "UserId", "AutoEssayLanguage" },
                unique: true,
                filter: "\"AutoEssayLanguage\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_DictionaryEntries_SourceCorrectionId",
                table: "DictionaryEntries",
                column: "SourceCorrectionId",
                filter: "\"SourceCorrectionId\" IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_DictionaryEntries_EssayCorrections_SourceCorrectionId",
                table: "DictionaryEntries",
                column: "SourceCorrectionId",
                principalTable: "EssayCorrections",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Questions_EssayCorrections_SourceCorrectionId",
                table: "Questions",
                column: "SourceCorrectionId",
                principalTable: "EssayCorrections",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_DictionaryEntries_EssayCorrections_SourceCorrectionId",
                table: "DictionaryEntries");

            migrationBuilder.DropForeignKey(
                name: "FK_Questions_EssayCorrections_SourceCorrectionId",
                table: "Questions");

            migrationBuilder.DropIndex(
                name: "IX_Questions_SourceCorrectionId",
                table: "Questions");

            migrationBuilder.DropIndex(
                name: "IX_Materials_UserId_AutoEssayLanguage",
                table: "Materials");

            migrationBuilder.DropIndex(
                name: "IX_DictionaryEntries_SourceCorrectionId",
                table: "DictionaryEntries");

            migrationBuilder.DropColumn(
                name: "SourceCorrectionId",
                table: "Questions");

            migrationBuilder.DropColumn(
                name: "AutoEssayLanguage",
                table: "Materials");

            migrationBuilder.DropColumn(
                name: "SourceCorrectionId",
                table: "DictionaryEntries");
        }
    }
}
