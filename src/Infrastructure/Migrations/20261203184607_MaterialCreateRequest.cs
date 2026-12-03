using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MaterialCreateRequest : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CreateRequestId",
                table: "Materials",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Materials_UserId_CreateRequestId",
                table: "Materials",
                columns: new[] { "UserId", "CreateRequestId" },
                unique: true,
                filter: "\"CreateRequestId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Materials_UserId_CreateRequestId",
                table: "Materials");

            migrationBuilder.DropColumn(
                name: "CreateRequestId",
                table: "Materials");
        }
    }
}
