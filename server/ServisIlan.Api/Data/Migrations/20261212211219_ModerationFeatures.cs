using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ServisIlan.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class ModerationFeatures : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_notifications_created_at",
                table: "notifications",
                column: "created_at");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_notifications_created_at",
                table: "notifications");
        }
    }
}
