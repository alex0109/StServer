using System;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StServer.Migrations
{
    /// <inheritdoc />
    public partial class EssayExamMode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<JsonDocument>(
                name: "UsedChallengeWords",
                table: "EssayReviews",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "WrittenOvertime",
                table: "EssayReviews",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<JsonDocument>(
                name: "ChallengeWords",
                table: "EssayDrafts",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ExamEndsAt",
                table: "EssayDrafts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ExamStartedAt",
                table: "EssayDrafts",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "UsedChallengeWords",
                table: "EssayReviews");

            migrationBuilder.DropColumn(
                name: "WrittenOvertime",
                table: "EssayReviews");

            migrationBuilder.DropColumn(
                name: "ChallengeWords",
                table: "EssayDrafts");

            migrationBuilder.DropColumn(
                name: "ExamEndsAt",
                table: "EssayDrafts");

            migrationBuilder.DropColumn(
                name: "ExamStartedAt",
                table: "EssayDrafts");
        }
    }
}
