using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StServer.Migrations
{
    /// <inheritdoc />
    public partial class EssayReadAloud : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "PodcastId",
                table: "SpeechUsages",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "EssayReviewId",
                table: "SpeechUsages",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AudioPath",
                table: "EssayReviews",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AudioStatus",
                table: "EssayReviews",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AudioUsageId",
                table: "EssayReviews",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EssayReviewId",
                table: "SpeechUsages");

            migrationBuilder.DropColumn(
                name: "AudioPath",
                table: "EssayReviews");

            migrationBuilder.DropColumn(
                name: "AudioStatus",
                table: "EssayReviews");

            migrationBuilder.DropColumn(
                name: "AudioUsageId",
                table: "EssayReviews");

            // Essay readings have no podcast: they keep their cost rows under an empty podcast id
            migrationBuilder.Sql("""UPDATE "SpeechUsages" SET "PodcastId" = '00000000-0000-0000-0000-000000000000' WHERE "PodcastId" IS NULL""");

            migrationBuilder.AlterColumn<Guid>(
                name: "PodcastId",
                table: "SpeechUsages",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
