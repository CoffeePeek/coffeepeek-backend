using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeePeek.Shops.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class AddLoyaltyGuestVisits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_LoyaltyMemberships_Values",
                table: "LoyaltyMemberships");

            migrationBuilder.AddColumn<int>(
                name: "BenefitKind",
                table: "LoyaltyRuleVersions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "DiscountPercent",
                table: "LoyaltyRuleVersions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "PrintedQrStamps",
                table: "LoyaltyRuleVersions",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<int>(
                name: "StampIntervalHours",
                table: "LoyaltyRuleVersions",
                type: "integer",
                nullable: false,
                defaultValue: 3);

            migrationBuilder.AddColumn<int>(
                name: "StampValidityDays",
                table: "LoyaltyRuleVersions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BenefitKind",
                table: "LoyaltyProgramDrafts",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "DiscountPercent",
                table: "LoyaltyProgramDrafts",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "PrintedQrStamps",
                table: "LoyaltyProgramDrafts",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<int>(
                name: "StampIntervalHours",
                table: "LoyaltyProgramDrafts",
                type: "integer",
                nullable: false,
                defaultValue: 3);

            migrationBuilder.AddColumn<int>(
                name: "StampValidityDays",
                table: "LoyaltyProgramDrafts",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "VisitId",
                table: "LoyaltyLedgerEntries",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "LoyaltyVisits",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BusinessId = table.Column<Guid>(type: "uuid", nullable: false),
                    MembershipId = table.Column<Guid>(type: "uuid", nullable: false),
                    PointId = table.Column<Guid>(type: "uuid", nullable: false),
                    RuleVersionId = table.Column<Guid>(type: "uuid", nullable: false),
                    DrinkId = table.Column<Guid>(type: "uuid", nullable: false),
                    Qr = table.Column<int>(type: "integer", nullable: false),
                    ShownByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    Result = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyVisits", x => new { x.BusinessId, x.Id });
                    table.UniqueConstraint("AK_LoyaltyVisits_BusinessId_Id_MembershipId", x => new { x.BusinessId, x.Id, x.MembershipId });
                    table.CheckConstraint("CK_LoyaltyVisits_Values", "(\"Qr\" = 0 AND \"ShownByUserId\" IS NULL OR \"Qr\" = 1 AND \"ShownByUserId\" IS NOT NULL) AND \"Result\" IN (0, 1)");
                    table.ForeignKey(
                        name: "FK_LoyaltyVisits_LoyaltyMemberships_BusinessId_MembershipId",
                        columns: x => new { x.BusinessId, x.MembershipId },
                        principalTable: "LoyaltyMemberships",
                        principalColumns: new[] { "BusinessId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoyaltyVisits_LoyaltyPoints_BusinessId_PointId",
                        columns: x => new { x.BusinessId, x.PointId },
                        principalTable: "LoyaltyPoints",
                        principalColumns: new[] { "BusinessId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoyaltyVisits_LoyaltyRuleVersions_BusinessId_RuleVersionId",
                        columns: x => new { x.BusinessId, x.RuleVersionId },
                        principalTable: "LoyaltyRuleVersions",
                        principalColumns: new[] { "BusinessId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoyaltyRuleVersions_GuestTerms",
                table: "LoyaltyRuleVersions",
                sql: "(\"BenefitKind\" = 0 AND \"DiscountPercent\" IS NULL OR \"BenefitKind\" IN (1, 2) AND \"DiscountPercent\" IS NOT NULL AND \"DiscountPercent\" BETWEEN 1 AND 99) AND (\"BenefitKind\" <> 2 OR \"Threshold\" = 1) AND \"StampIntervalHours\" BETWEEN 1 AND 168 AND (\"StampValidityDays\" IS NULL OR \"StampValidityDays\" > 0)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoyaltyProgramDrafts_GuestTerms",
                table: "LoyaltyProgramDrafts",
                sql: "(\"BenefitKind\" = 0 AND \"DiscountPercent\" IS NULL OR \"BenefitKind\" IN (1, 2) AND \"DiscountPercent\" IS NOT NULL AND \"DiscountPercent\" BETWEEN 1 AND 99) AND (\"BenefitKind\" <> 2 OR \"Threshold\" = 1) AND \"StampIntervalHours\" BETWEEN 1 AND 168 AND (\"StampValidityDays\" IS NULL OR \"StampValidityDays\" > 0)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoyaltyMemberships_Values",
                table: "LoyaltyMemberships",
                sql: "\"Threshold\" > 0 AND \"Progress\" >= 0 AND \"Progress\" <= \"Threshold\"");

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyLedgerEntries_BusinessId_VisitId_MembershipId",
                table: "LoyaltyLedgerEntries",
                columns: new[] { "BusinessId", "VisitId", "MembershipId" });

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyVisits_BusinessId_MembershipId_PointId_CreatedAtUtc",
                table: "LoyaltyVisits",
                columns: new[] { "BusinessId", "MembershipId", "PointId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyVisits_BusinessId_PointId",
                table: "LoyaltyVisits",
                columns: new[] { "BusinessId", "PointId" });

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyVisits_BusinessId_RuleVersionId",
                table: "LoyaltyVisits",
                columns: new[] { "BusinessId", "RuleVersionId" });

            migrationBuilder.AddForeignKey(
                name: "FK_LoyaltyLedgerEntries_LoyaltyVisits_BusinessId_VisitId_Membe~",
                table: "LoyaltyLedgerEntries",
                columns: new[] { "BusinessId", "VisitId", "MembershipId" },
                principalTable: "LoyaltyVisits",
                principalColumns: new[] { "BusinessId", "Id", "MembershipId" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM "LoyaltyVisits") OR
                    EXISTS (SELECT 1 FROM "LoyaltyRuleVersions" WHERE "BenefitKind" <> 0) OR
                    EXISTS (SELECT 1 FROM "LoyaltyProgramDrafts" WHERE "BenefitKind" <> 0) THEN
                        RAISE EXCEPTION 'Loyalty guest visits exist; pause programs instead of destructive rollback';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_LoyaltyLedgerEntries_LoyaltyVisits_BusinessId_VisitId_Membe~",
                table: "LoyaltyLedgerEntries");

            migrationBuilder.DropTable(
                name: "LoyaltyVisits");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LoyaltyRuleVersions_GuestTerms",
                table: "LoyaltyRuleVersions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LoyaltyProgramDrafts_GuestTerms",
                table: "LoyaltyProgramDrafts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_LoyaltyMemberships_Values",
                table: "LoyaltyMemberships");

            migrationBuilder.DropIndex(
                name: "IX_LoyaltyLedgerEntries_BusinessId_VisitId_MembershipId",
                table: "LoyaltyLedgerEntries");

            migrationBuilder.DropColumn(
                name: "BenefitKind",
                table: "LoyaltyRuleVersions");

            migrationBuilder.DropColumn(
                name: "DiscountPercent",
                table: "LoyaltyRuleVersions");

            migrationBuilder.DropColumn(
                name: "PrintedQrStamps",
                table: "LoyaltyRuleVersions");

            migrationBuilder.DropColumn(
                name: "StampIntervalHours",
                table: "LoyaltyRuleVersions");

            migrationBuilder.DropColumn(
                name: "StampValidityDays",
                table: "LoyaltyRuleVersions");

            migrationBuilder.DropColumn(
                name: "BenefitKind",
                table: "LoyaltyProgramDrafts");

            migrationBuilder.DropColumn(
                name: "DiscountPercent",
                table: "LoyaltyProgramDrafts");

            migrationBuilder.DropColumn(
                name: "PrintedQrStamps",
                table: "LoyaltyProgramDrafts");

            migrationBuilder.DropColumn(
                name: "StampIntervalHours",
                table: "LoyaltyProgramDrafts");

            migrationBuilder.DropColumn(
                name: "StampValidityDays",
                table: "LoyaltyProgramDrafts");

            migrationBuilder.DropColumn(
                name: "VisitId",
                table: "LoyaltyLedgerEntries");

            migrationBuilder.AddCheckConstraint(
                name: "CK_LoyaltyMemberships_Values",
                table: "LoyaltyMemberships",
                sql: "\"Threshold\" > 0 AND \"Progress\" >= 0 AND \"Progress\" < \"Threshold\"");
        }
    }
}
