using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeePeek.Shops.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class AddLoyaltyPrograms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LoyaltyCampaignPoints",
                columns: table => new
                {
                    BusinessId = table.Column<Guid>(type: "uuid", nullable: false),
                    CampaignId = table.Column<Guid>(type: "uuid", nullable: false),
                    PointId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyCampaignPoints", x => new { x.BusinessId, x.CampaignId, x.PointId });
                    table.ForeignKey(
                        name: "FK_LoyaltyCampaignPoints_LoyaltyCampaigns_BusinessId_CampaignId",
                        columns: x => new { x.BusinessId, x.CampaignId },
                        principalTable: "LoyaltyCampaigns",
                        principalColumns: new[] { "BusinessId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoyaltyCampaignPoints_LoyaltyPoints_BusinessId_PointId",
                        columns: x => new { x.BusinessId, x.PointId },
                        principalTable: "LoyaltyPoints",
                        principalColumns: new[] { "BusinessId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoyaltyProgramDrafts",
                columns: table => new
                {
                    BusinessId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Threshold = table.Column<int>(type: "integer", nullable: false),
                    EligibleDrinkIds = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    RewardDrinkIds = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    PointIds = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    DiscountedAccrual = table.Column<bool>(type: "boolean", nullable: false),
                    RewardValidityDays = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyProgramDrafts", x => new { x.BusinessId, x.ProgramId });
                    table.CheckConstraint("CK_LoyaltyProgramDrafts_Terms", "\"Threshold\" > 0 AND \"RewardValidityDays\" > 0 AND cardinality(\"EligibleDrinkIds\") > 0 AND cardinality(\"RewardDrinkIds\") > 0 AND cardinality(\"PointIds\") > 0");
                    table.ForeignKey(
                        name: "FK_LoyaltyProgramDrafts_LoyaltyPrograms_BusinessId_ProgramId",
                        columns: x => new { x.BusinessId, x.ProgramId },
                        principalTable: "LoyaltyPrograms",
                        principalColumns: new[] { "BusinessId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoyaltyRulePoints",
                columns: table => new
                {
                    BusinessId = table.Column<Guid>(type: "uuid", nullable: false),
                    RuleVersionId = table.Column<Guid>(type: "uuid", nullable: false),
                    PointId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyRulePoints", x => new { x.BusinessId, x.RuleVersionId, x.PointId });
                    table.ForeignKey(
                        name: "FK_LoyaltyRulePoints_LoyaltyPoints_BusinessId_PointId",
                        columns: x => new { x.BusinessId, x.PointId },
                        principalTable: "LoyaltyPoints",
                        principalColumns: new[] { "BusinessId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoyaltyRulePoints_LoyaltyRuleVersions_BusinessId_RuleVersio~",
                        columns: x => new { x.BusinessId, x.RuleVersionId },
                        principalTable: "LoyaltyRuleVersions",
                        principalColumns: new[] { "BusinessId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyPrograms_Id",
                table: "LoyaltyPrograms",
                column: "Id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyOperationReceipts_ActorId_Operation_RequestId",
                table: "LoyaltyOperationReceipts",
                columns: new[] { "ActorId", "Operation", "RequestId" },
                unique: true,
                filter: "\"Operation\" = 'CreateBusiness'");

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyMemberships_Id",
                table: "LoyaltyMemberships",
                column: "Id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyCoupons_Id",
                table: "LoyaltyCoupons",
                column: "Id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyCampaigns_Id",
                table: "LoyaltyCampaigns",
                column: "Id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyCampaignPoints_BusinessId_PointId",
                table: "LoyaltyCampaignPoints",
                columns: new[] { "BusinessId", "PointId" });

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyRulePoints_BusinessId_PointId",
                table: "LoyaltyRulePoints",
                columns: new[] { "BusinessId", "PointId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM "LoyaltyProgramDrafts") OR
                       EXISTS (SELECT 1 FROM "LoyaltyRulePoints") OR
                       EXISTS (SELECT 1 FROM "LoyaltyCampaignPoints") THEN
                        RAISE EXCEPTION 'Loyalty program data exists; disable API instead of destructive rollback';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "LoyaltyCampaignPoints");

            migrationBuilder.DropTable(
                name: "LoyaltyProgramDrafts");

            migrationBuilder.DropTable(
                name: "LoyaltyRulePoints");

            migrationBuilder.DropIndex(
                name: "IX_LoyaltyPrograms_Id",
                table: "LoyaltyPrograms");

            migrationBuilder.DropIndex(
                name: "IX_LoyaltyOperationReceipts_ActorId_Operation_RequestId",
                table: "LoyaltyOperationReceipts");

            migrationBuilder.DropIndex(
                name: "IX_LoyaltyMemberships_Id",
                table: "LoyaltyMemberships");

            migrationBuilder.DropIndex(
                name: "IX_LoyaltyCoupons_Id",
                table: "LoyaltyCoupons");

            migrationBuilder.DropIndex(
                name: "IX_LoyaltyCampaigns_Id",
                table: "LoyaltyCampaigns");
        }
    }
}
