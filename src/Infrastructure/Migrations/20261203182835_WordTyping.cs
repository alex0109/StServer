using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class WordTyping : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Exercise",
                table: "FlashcardSessions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Exercise",
                table: "FlashcardReviews",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "Overridden",
                table: "FlashcardReviews",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "Verdict",
                table: "FlashcardReviews",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<List<string>>(
                name: "Alternatives",
                table: "DictionaryEntries",
                type: "text[]",
                nullable: false,
                // Words saved before have no alternatives
                defaultValueSql: "'{}'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Exercise",
                table: "FlashcardSessions");

            migrationBuilder.DropColumn(
                name: "Exercise",
                table: "FlashcardReviews");

            migrationBuilder.DropColumn(
                name: "Overridden",
                table: "FlashcardReviews");

            migrationBuilder.DropColumn(
                name: "Verdict",
                table: "FlashcardReviews");

            migrationBuilder.DropColumn(
                name: "Alternatives",
                table: "DictionaryEntries");
        }
    }
}
