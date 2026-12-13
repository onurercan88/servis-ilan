using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ServisIlan.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class SavedSearches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "alerted_at",
                table: "listings",
                type: "timestamp with time zone",
                nullable: true);

            // Zaten onaylı ilanlar duyurulmuş sayılır: düzenlenip yeniden onaylanınca "yeni ilan" bildirimi üretmesinler.
            migrationBuilder.Sql("UPDATE listings SET alerted_at = published_at WHERE moderation = 'approved';");

            migrationBuilder.CreateTable(
                name: "saved_searches",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    criteria = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    type = table.Column<string>(type: "text", nullable: true),
                    province = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_saved_searches", x => x.id);
                    table.ForeignKey(
                        name: "fk_saved_searches_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_saved_searches_prefilter",
                table: "saved_searches",
                columns: new[] { "province", "type" });

            migrationBuilder.CreateIndex(
                name: "ix_saved_searches_user_created",
                table: "saved_searches",
                columns: new[] { "user_id", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "saved_searches");

            migrationBuilder.DropColumn(
                name: "alerted_at",
                table: "listings");
        }
    }
}
