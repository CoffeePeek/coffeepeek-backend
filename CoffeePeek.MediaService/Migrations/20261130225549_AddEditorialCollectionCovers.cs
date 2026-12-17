using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeePeek.MediaService.Migrations
{
    /// <inheritdoc />
    public partial class AddEditorialCollectionCovers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EditorialCropJson",
                table: "Photos",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EditorialSourceContentType",
                table: "Photos",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "EditorialUploadedById",
                table: "Photos",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM "Photos" WHERE "OwnerType" = 'EditorialCollection') THEN
                        RAISE EXCEPTION 'Editorial cover bindings exist; preserve them before schema rollback.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropColumn(
                name: "EditorialCropJson",
                table: "Photos");

            migrationBuilder.DropColumn(
                name: "EditorialSourceContentType",
                table: "Photos");

            migrationBuilder.DropColumn(
                name: "EditorialUploadedById",
                table: "Photos");
        }
    }
}
