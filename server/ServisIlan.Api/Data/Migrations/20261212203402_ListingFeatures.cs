using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ServisIlan.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class ListingFeatures : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "owner_search",
                table: "listings",
                type: "character varying(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateIndex(
                name: "ix_listings_public_published",
                table: "listings",
                columns: new[] { "published_at", "id" },
                descending: new bool[0],
                filter: "moderation = 'approved' AND status = 'published'");

            migrationBuilder.CreateIndex(
                name: "ux_listing_reports_listing_reporter",
                table: "listing_reports",
                columns: new[] { "listing_id", "reporter_id" },
                unique: true,
                filter: "reporter_id IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_listings_public_published",
                table: "listings");

            migrationBuilder.DropIndex(
                name: "ux_listing_reports_listing_reporter",
                table: "listing_reports");

            migrationBuilder.DropColumn(
                name: "owner_search",
                table: "listings");
        }
    }
}
