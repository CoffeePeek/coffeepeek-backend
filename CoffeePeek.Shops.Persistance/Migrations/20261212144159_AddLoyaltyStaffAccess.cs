using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeePeek.Shops.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class AddLoyaltyStaffAccess : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LoyaltyStaffInvitations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BusinessId = table.Column<Guid>(type: "uuid", nullable: false),
                    RecipientUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatorUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    Fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ProtectedToken = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    AcceptedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CancelledAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    AcceptRequestId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyStaffInvitations", x => new { x.BusinessId, x.Id });
                    table.UniqueConstraint("AK_LoyaltyStaffInvitations_BusinessId_Id_RecipientUserId", x => new { x.BusinessId, x.Id, x.RecipientUserId });
                    table.CheckConstraint("CK_LoyaltyStaffInvitations_Validity", "\"ExpiresAtUtc\" > \"CreatedAtUtc\" AND \"ExpiresAtUtc\" <= \"CreatedAtUtc\" + interval '7 days' AND ((\"AcceptedAtUtc\" IS NULL AND \"AcceptRequestId\" IS NULL) OR (\"AcceptedAtUtc\" IS NOT NULL AND \"AcceptRequestId\" IS NOT NULL))");
                    table.ForeignKey(
                        name: "FK_LoyaltyStaffInvitations_LoyaltyBusinesses_BusinessId",
                        column: x => x.BusinessId,
                        principalTable: "LoyaltyBusinesses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoyaltyInvitationPoints",
                columns: table => new
                {
                    BusinessId = table.Column<Guid>(type: "uuid", nullable: false),
                    InvitationId = table.Column<Guid>(type: "uuid", nullable: false),
                    PointId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyInvitationPoints", x => new { x.BusinessId, x.InvitationId, x.PointId });
                    table.ForeignKey(
                        name: "FK_LoyaltyInvitationPoints_LoyaltyPoints_BusinessId_PointId",
                        columns: x => new { x.BusinessId, x.PointId },
                        principalTable: "LoyaltyPoints",
                        principalColumns: new[] { "BusinessId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoyaltyInvitationPoints_LoyaltyStaffInvitations_BusinessId_~",
                        columns: x => new { x.BusinessId, x.InvitationId },
                        principalTable: "LoyaltyStaffInvitations",
                        principalColumns: new[] { "BusinessId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoyaltyStaffGrants",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BusinessId = table.Column<Guid>(type: "uuid", nullable: false),
                    InvitationId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RevokedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RevokedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    RevokeRequestId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyStaffGrants", x => new { x.BusinessId, x.Id });
                    table.CheckConstraint("CK_LoyaltyStaffGrants_Revocation", "\"Revision\" >= 0 AND ((\"IsActive\" AND \"RevokedAtUtc\" IS NULL AND \"RevokedByUserId\" IS NULL AND \"RevokeRequestId\" IS NULL) OR (NOT \"IsActive\" AND \"RevokedAtUtc\" IS NOT NULL AND \"RevokedByUserId\" IS NOT NULL AND \"RevokeRequestId\" IS NOT NULL))");
                    table.ForeignKey(
                        name: "FK_LoyaltyStaffGrants_LoyaltyStaffInvitations_BusinessId_Invit~",
                        columns: x => new { x.BusinessId, x.InvitationId, x.UserId },
                        principalTable: "LoyaltyStaffInvitations",
                        principalColumns: new[] { "BusinessId", "Id", "RecipientUserId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoyaltyGrantPoints",
                columns: table => new
                {
                    BusinessId = table.Column<Guid>(type: "uuid", nullable: false),
                    GrantId = table.Column<Guid>(type: "uuid", nullable: false),
                    PointId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyGrantPoints", x => new { x.BusinessId, x.GrantId, x.PointId });
                    table.ForeignKey(
                        name: "FK_LoyaltyGrantPoints_LoyaltyPoints_BusinessId_PointId",
                        columns: x => new { x.BusinessId, x.PointId },
                        principalTable: "LoyaltyPoints",
                        principalColumns: new[] { "BusinessId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoyaltyGrantPoints_LoyaltyStaffGrants_BusinessId_GrantId",
                        columns: x => new { x.BusinessId, x.GrantId },
                        principalTable: "LoyaltyStaffGrants",
                        principalColumns: new[] { "BusinessId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyGrantPoints_BusinessId_PointId",
                table: "LoyaltyGrantPoints",
                columns: new[] { "BusinessId", "PointId" });

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyInvitationPoints_BusinessId_PointId",
                table: "LoyaltyInvitationPoints",
                columns: new[] { "BusinessId", "PointId" });

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyStaffGrants_BusinessId_InvitationId",
                table: "LoyaltyStaffGrants",
                columns: new[] { "BusinessId", "InvitationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyStaffGrants_BusinessId_InvitationId_UserId",
                table: "LoyaltyStaffGrants",
                columns: new[] { "BusinessId", "InvitationId", "UserId" });

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyStaffGrants_BusinessId_RevokedByUserId_RevokeRequest~",
                table: "LoyaltyStaffGrants",
                columns: new[] { "BusinessId", "RevokedByUserId", "RevokeRequestId" },
                unique: true,
                filter: "\"RevokeRequestId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyStaffGrants_BusinessId_UserId",
                table: "LoyaltyStaffGrants",
                columns: new[] { "BusinessId", "UserId" },
                unique: true,
                filter: "\"IsActive\" = true");

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyStaffInvitations_BusinessId_CreatorUserId_RequestId",
                table: "LoyaltyStaffInvitations",
                columns: new[] { "BusinessId", "CreatorUserId", "RequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyStaffInvitations_BusinessId_RecipientUserId_AcceptRe~",
                table: "LoyaltyStaffInvitations",
                columns: new[] { "BusinessId", "RecipientUserId", "AcceptRequestId" },
                unique: true,
                filter: "\"AcceptRequestId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM "LoyaltyStaffInvitations") OR
                       EXISTS (SELECT 1 FROM "LoyaltyInvitationPoints") OR
                       EXISTS (SELECT 1 FROM "LoyaltyStaffGrants") OR
                       EXISTS (SELECT 1 FROM "LoyaltyGrantPoints") THEN
                        RAISE EXCEPTION 'Loyalty staff access data exists; disable API instead of destructive rollback';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "LoyaltyGrantPoints");

            migrationBuilder.DropTable(
                name: "LoyaltyInvitationPoints");

            migrationBuilder.DropTable(
                name: "LoyaltyStaffGrants");

            migrationBuilder.DropTable(
                name: "LoyaltyStaffInvitations");
        }
    }
}
