using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeePeek.Shops.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class AddEditorialCollections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EditorialCollectionAudits",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CollectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    Action = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    FromRevisionId = table.Column<Guid>(type: "uuid", nullable: true),
                    ToRevisionId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EditorialCollectionAudits", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "EditorialCollectionOperations",
                columns: table => new
                {
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    CollectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ResponseJson = table.Column<string>(type: "jsonb", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EditorialCollectionOperations", x => new { x.ActorId, x.RequestId });
                });

            migrationBuilder.CreateTable(
                name: "EditorialCollectionRevisionItems",
                columns: table => new
                {
                    RevisionId = table.Column<Guid>(type: "uuid", nullable: false),
                    ShopId = table.Column<Guid>(type: "uuid", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    NoteRu = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    NoteBe = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EditorialCollectionRevisionItems", x => new { x.RevisionId, x.ShopId });
                });

            migrationBuilder.CreateTable(
                name: "EditorialCollectionRevisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CollectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Number = table.Column<long>(type: "bigint", nullable: false),
                    TitleRu = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    TitleBe = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    DescriptionRu = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    DescriptionBe = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Scope = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    CityId = table.Column<Guid>(type: "uuid", nullable: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    CoverPhotoId = table.Column<Guid>(type: "uuid", nullable: true),
                    CoverStorageKey = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    CoverContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    CoverSizeBytes = table.Column<long>(type: "bigint", nullable: true),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EditorialCollectionRevisions", x => x.Id);
                    table.CheckConstraint("CK_EditorialCollectionRevisions_Order", "\"SortOrder\" >= 0 AND \"SortOrder\" <= 100000");
                    table.CheckConstraint("CK_EditorialCollectionRevisions_Scope", "(\"Scope\" = 'Global' AND \"CityId\" IS NULL) OR (\"Scope\" = 'City' AND \"CityId\" IS NOT NULL)");
                });

            migrationBuilder.CreateTable(
                name: "EditorialCollections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Slug = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    DraftRevisionId = table.Column<Guid>(type: "uuid", nullable: true),
                    PublishedRevisionId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PublishedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EditorialCollections", x => x.Id);
                    table.CheckConstraint("CK_EditorialCollections_Status", "\"Status\" IN ('Draft', 'Published', 'Hidden')");
                    table.ForeignKey(
                        name: "FK_EditorialCollections_EditorialCollectionRevisions_DraftRevi~",
                        column: x => x.DraftRevisionId,
                        principalTable: "EditorialCollectionRevisions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EditorialCollections_EditorialCollectionRevisions_Published~",
                        column: x => x.PublishedRevisionId,
                        principalTable: "EditorialCollectionRevisions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EditorialCollectionAudits_CollectionId_CreatedAtUtc",
                table: "EditorialCollectionAudits",
                columns: new[] { "CollectionId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_EditorialCollectionOperations_CollectionId",
                table: "EditorialCollectionOperations",
                column: "CollectionId");

            migrationBuilder.CreateIndex(
                name: "IX_EditorialCollectionRevisionItems_RevisionId_Position",
                table: "EditorialCollectionRevisionItems",
                columns: new[] { "RevisionId", "Position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EditorialCollectionRevisions_CollectionId_Number",
                table: "EditorialCollectionRevisions",
                columns: new[] { "CollectionId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EditorialCollectionRevisions_CoverPhotoId",
                table: "EditorialCollectionRevisions",
                column: "CoverPhotoId");

            migrationBuilder.CreateIndex(
                name: "IX_EditorialCollections_DraftRevisionId",
                table: "EditorialCollections",
                column: "DraftRevisionId");

            migrationBuilder.CreateIndex(
                name: "IX_EditorialCollections_PublishedRevisionId",
                table: "EditorialCollections",
                column: "PublishedRevisionId");

            migrationBuilder.CreateIndex(
                name: "IX_EditorialCollections_Slug",
                table: "EditorialCollections",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EditorialCollections_Status_UpdatedAtUtc",
                table: "EditorialCollections",
                columns: new[] { "Status", "UpdatedAtUtc" });

            migrationBuilder.AddForeignKey(
                name: "FK_EditorialCollectionAudits_EditorialCollections_CollectionId",
                table: "EditorialCollectionAudits",
                column: "CollectionId",
                principalTable: "EditorialCollections",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EditorialCollectionOperations_EditorialCollections_Collecti~",
                table: "EditorialCollectionOperations",
                column: "CollectionId",
                principalTable: "EditorialCollections",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EditorialCollectionRevisionItems_EditorialCollectionRevisio~",
                table: "EditorialCollectionRevisionItems",
                column: "RevisionId",
                principalTable: "EditorialCollectionRevisions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_EditorialCollectionRevisions_EditorialCollections_Collectio~",
                table: "EditorialCollectionRevisions",
                column: "CollectionId",
                principalTable: "EditorialCollections",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM "EditorialCollections") THEN
                        RAISE EXCEPTION 'Editorial collections exist; preserve their revisions and audit before schema rollback.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_EditorialCollectionRevisions_EditorialCollections_Collectio~",
                table: "EditorialCollectionRevisions");

            migrationBuilder.DropTable(
                name: "EditorialCollectionAudits");

            migrationBuilder.DropTable(
                name: "EditorialCollectionOperations");

            migrationBuilder.DropTable(
                name: "EditorialCollectionRevisionItems");

            migrationBuilder.DropTable(
                name: "EditorialCollections");

            migrationBuilder.DropTable(
                name: "EditorialCollectionRevisions");
        }
    }
}
