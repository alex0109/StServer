using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LibraryLabels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ProposedExamFormat",
                table: "LibraryRequests",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProposedLanguage",
                table: "LibraryRequests",
                type: "character varying(8)",
                maxLength: 8,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProposedLevel",
                table: "LibraryRequests",
                type: "character varying(4)",
                maxLength: 4,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExamFormat",
                table: "LibraryItems",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Language",
                table: "LibraryItems",
                type: "character varying(8)",
                maxLength: 8,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Level",
                table: "LibraryItems",
                type: "character varying(4)",
                maxLength: 4,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ProposedExamFormat",
                table: "LibraryRequests");

            migrationBuilder.DropColumn(
                name: "ProposedLanguage",
                table: "LibraryRequests");

            migrationBuilder.DropColumn(
                name: "ProposedLevel",
                table: "LibraryRequests");

            migrationBuilder.DropColumn(
                name: "ExamFormat",
                table: "LibraryItems");

            migrationBuilder.DropColumn(
                name: "Language",
                table: "LibraryItems");

            migrationBuilder.DropColumn(
                name: "Level",
                table: "LibraryItems");
        }
    }
}
