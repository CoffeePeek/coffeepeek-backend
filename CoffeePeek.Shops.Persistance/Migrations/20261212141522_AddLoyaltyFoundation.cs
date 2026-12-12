using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeePeek.Shops.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class AddLoyaltyFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LoyaltyBusinesses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyBusinesses", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LoyaltyOperationReceipts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BusinessId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    Operation = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ResponseJson = table.Column<string>(type: "jsonb", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyOperationReceipts", x => new { x.BusinessId, x.Id });
                    table.ForeignKey(
                        name: "FK_LoyaltyOperationReceipts_LoyaltyBusinesses_BusinessId",
                        column: x => x.BusinessId,
                        principalTable: "LoyaltyBusinesses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoyaltyPoints",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BusinessId = table.Column<Guid>(type: "uuid", nullable: false),
                    ShopId = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerBindingRevision = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyPoints", x => new { x.BusinessId, x.Id });
                    table.CheckConstraint("CK_LoyaltyPoints_Revision", "\"OwnerBindingRevision\" >= 0");
                    table.ForeignKey(
                        name: "FK_LoyaltyPoints_LoyaltyBusinesses_BusinessId",
                        column: x => x.BusinessId,
                        principalTable: "LoyaltyBusinesses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoyaltyPoints_Shops_ShopId",
                        column: x => x.ShopId,
                        principalTable: "Shops",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoyaltyCampaigns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BusinessId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    DiscountPercent = table.Column<decimal>(type: "numeric", nullable: true),
                    DrinkIds = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    Limit = table.Column<int>(type: "integer", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Published = table.Column<bool>(type: "boolean", nullable: false),
                    Stopped = table.Column<bool>(type: "boolean", nullable: false),
                    IssuedCount = table.Column<int>(type: "integer", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyCampaigns", x => new { x.BusinessId, x.Id });
                    table.CheckConstraint("CK_LoyaltyCampaigns_Values", "\"Limit\" > 0 AND \"IssuedCount\" >= 0 AND \"IssuedCount\" <= \"Limit\" AND \"ExpiresAtUtc\" > \"CreatedAtUtc\" AND ((\"Kind\" = 0 AND \"DiscountPercent\" IS NOT NULL AND \"DiscountPercent\" > 0 AND \"DiscountPercent\" <= 100) OR (\"Kind\" = 1 AND \"DiscountPercent\" IS NULL))");
                });

            migrationBuilder.CreateTable(
                name: "LoyaltyCouponRestorations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BusinessId = table.Column<Guid>(type: "uuid", nullable: false),
                    CouponId = table.Column<Guid>(type: "uuid", nullable: false),
                    OriginRedemptionId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    Reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyCouponRestorations", x => new { x.BusinessId, x.Id });
                });

            migrationBuilder.CreateTable(
                name: "LoyaltyCoupons",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BusinessId = table.Column<Guid>(type: "uuid", nullable: false),
                    MembershipId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CampaignId = table.Column<Guid>(type: "uuid", nullable: true),
                    SourceOrderId = table.Column<Guid>(type: "uuid", nullable: true),
                    SourceCycle = table.Column<int>(type: "integer", nullable: true),
                    DrinkIds = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    DiscountPercent = table.Column<decimal>(type: "numeric", nullable: true),
                    ExpiresAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyCoupons", x => new { x.BusinessId, x.Id });
                    table.UniqueConstraint("AK_LoyaltyCoupons_BusinessId_Id_MembershipId", x => new { x.BusinessId, x.Id, x.MembershipId });
                    table.CheckConstraint("CK_LoyaltyCoupons_Values", "\"ExpiresAtUtc\" > \"CreatedAtUtc\" AND \"Status\" BETWEEN 0 AND 3 AND ((\"CampaignId\" IS NOT NULL AND \"SourceOrderId\" IS NULL AND \"SourceCycle\" IS NULL) OR (\"CampaignId\" IS NULL AND \"SourceOrderId\" IS NOT NULL AND \"SourceCycle\" IS NOT NULL AND \"SourceCycle\" > 0)) AND (\"SourceOrderId\" IS NULL OR \"DiscountPercent\" IS NULL) AND (\"DiscountPercent\" IS NULL OR (\"DiscountPercent\" > 0 AND \"DiscountPercent\" <= 100))");
                    table.ForeignKey(
                        name: "FK_LoyaltyCoupons_LoyaltyCampaigns_BusinessId_CampaignId",
                        columns: x => new { x.BusinessId, x.CampaignId },
                        principalTable: "LoyaltyCampaigns",
                        principalColumns: new[] { "BusinessId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoyaltyLedgerEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BusinessId = table.Column<Guid>(type: "uuid", nullable: false),
                    MembershipId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    OrderId = table.Column<Guid>(type: "uuid", nullable: true),
                    CouponId = table.Column<Guid>(type: "uuid", nullable: true),
                    OriginEntryId = table.Column<Guid>(type: "uuid", nullable: true),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    StampDelta = table.Column<int>(type: "integer", nullable: false),
                    Reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyLedgerEntries", x => new { x.BusinessId, x.Id });
                    table.UniqueConstraint("AK_LoyaltyLedgerEntries_BusinessId_Id_MembershipId", x => new { x.BusinessId, x.Id, x.MembershipId });
                    table.CheckConstraint("CK_LoyaltyLedgerEntries_Values", "\"Kind\" BETWEEN 0 AND 6 AND ((\"Kind\" IN (0, 5) AND \"StampDelta\" > 0) OR (\"Kind\" = 1 AND \"StampDelta\" < 0) OR (\"Kind\" IN (2, 3, 4) AND \"StampDelta\" = 0) OR \"Kind\" = 6)");
                    table.ForeignKey(
                        name: "FK_LoyaltyLedgerEntries_LoyaltyCoupons_BusinessId_CouponId_Mem~",
                        columns: x => new { x.BusinessId, x.CouponId, x.MembershipId },
                        principalTable: "LoyaltyCoupons",
                        principalColumns: new[] { "BusinessId", "Id", "MembershipId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoyaltyLedgerEntries_LoyaltyLedgerEntries_BusinessId_Origin~",
                        columns: x => new { x.BusinessId, x.OriginEntryId, x.MembershipId },
                        principalTable: "LoyaltyLedgerEntries",
                        principalColumns: new[] { "BusinessId", "Id", "MembershipId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoyaltyMemberships",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BusinessId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    RuleVersionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Threshold = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Progress = table.Column<int>(type: "integer", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyMemberships", x => new { x.BusinessId, x.Id });
                    table.UniqueConstraint("AK_LoyaltyMemberships_BusinessId_Id_UserId", x => new { x.BusinessId, x.Id, x.UserId });
                    table.CheckConstraint("CK_LoyaltyMemberships_Values", "\"Threshold\" > 0 AND \"Progress\" >= 0 AND \"Progress\" < \"Threshold\"");
                });

            migrationBuilder.CreateTable(
                name: "LoyaltyOrders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BusinessId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClientOrderId = table.Column<Guid>(type: "uuid", nullable: false),
                    MembershipId = table.Column<Guid>(type: "uuid", nullable: false),
                    PointId = table.Column<Guid>(type: "uuid", nullable: false),
                    SelectedCouponId = table.Column<Guid>(type: "uuid", nullable: true),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    Fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    State = table.Column<int>(type: "integer", nullable: false),
                    QuoteRevision = table.Column<int>(type: "integer", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyOrders", x => new { x.BusinessId, x.Id });
                    table.UniqueConstraint("AK_LoyaltyOrders_BusinessId_Id_MembershipId", x => new { x.BusinessId, x.Id, x.MembershipId });
                    table.CheckConstraint("CK_LoyaltyOrders_Values", "\"ExpiresAtUtc\" > \"CreatedAtUtc\" AND \"QuoteRevision\" > 0 AND \"State\" BETWEEN 0 AND 4");
                    table.ForeignKey(
                        name: "FK_LoyaltyOrders_LoyaltyCoupons_BusinessId_SelectedCouponId_Me~",
                        columns: x => new { x.BusinessId, x.SelectedCouponId, x.MembershipId },
                        principalTable: "LoyaltyCoupons",
                        principalColumns: new[] { "BusinessId", "Id", "MembershipId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoyaltyOrders_LoyaltyMemberships_BusinessId_MembershipId",
                        columns: x => new { x.BusinessId, x.MembershipId },
                        principalTable: "LoyaltyMemberships",
                        principalColumns: new[] { "BusinessId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoyaltyOrders_LoyaltyPoints_BusinessId_PointId",
                        columns: x => new { x.BusinessId, x.PointId },
                        principalTable: "LoyaltyPoints",
                        principalColumns: new[] { "BusinessId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoyaltyPaperTransfers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BusinessId = table.Column<Guid>(type: "uuid", nullable: false),
                    MembershipId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    VerifiedStampCount = table.Column<int>(type: "integer", nullable: false),
                    Reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyPaperTransfers", x => new { x.BusinessId, x.Id });
                    table.CheckConstraint("CK_LoyaltyPaperTransfers_Values", "\"VerifiedStampCount\" > 0");
                    table.ForeignKey(
                        name: "FK_LoyaltyPaperTransfers_LoyaltyMemberships_BusinessId_Members~",
                        columns: x => new { x.BusinessId, x.MembershipId },
                        principalTable: "LoyaltyMemberships",
                        principalColumns: new[] { "BusinessId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoyaltyOrderSnapshots",
                columns: table => new
                {
                    BusinessId = table.Column<Guid>(type: "uuid", nullable: false),
                    OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                    PayloadJson = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyOrderSnapshots", x => new { x.BusinessId, x.OrderId });
                    table.ForeignKey(
                        name: "FK_LoyaltyOrderSnapshots_LoyaltyOrders_BusinessId_OrderId",
                        columns: x => new { x.BusinessId, x.OrderId },
                        principalTable: "LoyaltyOrders",
                        principalColumns: new[] { "BusinessId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoyaltyReviewCases",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BusinessId = table.Column<Guid>(type: "uuid", nullable: false),
                    OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReasonCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Resolved = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyReviewCases", x => new { x.BusinessId, x.Id });
                    table.ForeignKey(
                        name: "FK_LoyaltyReviewCases_LoyaltyOrders_BusinessId_OrderId",
                        columns: x => new { x.BusinessId, x.OrderId },
                        principalTable: "LoyaltyOrders",
                        principalColumns: new[] { "BusinessId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoyaltyPrograms",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BusinessId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CurrentRuleVersionId = table.Column<Guid>(type: "uuid", nullable: true),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyPrograms", x => new { x.BusinessId, x.Id });
                    table.CheckConstraint("CK_LoyaltyPrograms_Values", "\"Status\" BETWEEN 0 AND 4 AND (\"Status\" NOT IN (1, 2, 3) OR \"CurrentRuleVersionId\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_LoyaltyPrograms_LoyaltyBusinesses_BusinessId",
                        column: x => x.BusinessId,
                        principalTable: "LoyaltyBusinesses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LoyaltyRuleVersions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BusinessId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: false),
                    Threshold = table.Column<int>(type: "integer", nullable: false),
                    EligibleDrinkIds = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    RewardDrinkIds = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    DiscountedAccrual = table.Column<bool>(type: "boolean", nullable: false),
                    RewardValidityDays = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyRuleVersions", x => new { x.BusinessId, x.Id });
                    table.UniqueConstraint("AK_LoyaltyRuleVersions_BusinessId_Id_ProgramId", x => new { x.BusinessId, x.Id, x.ProgramId });
                    table.UniqueConstraint("AK_LoyaltyRuleVersions_BusinessId_Id_ProgramId_Threshold", x => new { x.BusinessId, x.Id, x.ProgramId, x.Threshold });
                    table.CheckConstraint("CK_LoyaltyRuleVersions_Values", "\"Number\" > 0 AND \"Threshold\" > 0 AND \"RewardValidityDays\" > 0 AND cardinality(\"EligibleDrinkIds\") > 0 AND cardinality(\"RewardDrinkIds\") > 0");
                    table.ForeignKey(
                        name: "FK_LoyaltyRuleVersions_LoyaltyPrograms_BusinessId_ProgramId",
                        columns: x => new { x.BusinessId, x.ProgramId },
                        principalTable: "LoyaltyPrograms",
                        principalColumns: new[] { "BusinessId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyCampaigns_BusinessId_ProgramId",
                table: "LoyaltyCampaigns",
                columns: new[] { "BusinessId", "ProgramId" });

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyCouponRestorations_BusinessId_CouponId",
                table: "LoyaltyCouponRestorations",
                columns: new[] { "BusinessId", "CouponId" });

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyCouponRestorations_BusinessId_OriginRedemptionId",
                table: "LoyaltyCouponRestorations",
                columns: new[] { "BusinessId", "OriginRedemptionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyCoupons_BusinessId_CampaignId_UserId",
                table: "LoyaltyCoupons",
                columns: new[] { "BusinessId", "CampaignId", "UserId" },
                unique: true,
                filter: "\"CampaignId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyCoupons_BusinessId_MembershipId_UserId",
                table: "LoyaltyCoupons",
                columns: new[] { "BusinessId", "MembershipId", "UserId" });

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyCoupons_BusinessId_SourceOrderId_MembershipId",
                table: "LoyaltyCoupons",
                columns: new[] { "BusinessId", "SourceOrderId", "MembershipId" });

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyCoupons_BusinessId_SourceOrderId_SourceCycle",
                table: "LoyaltyCoupons",
                columns: new[] { "BusinessId", "SourceOrderId", "SourceCycle" },
                unique: true,
                filter: "\"SourceOrderId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyLedgerEntries_BusinessId_CouponId_MembershipId",
                table: "LoyaltyLedgerEntries",
                columns: new[] { "BusinessId", "CouponId", "MembershipId" });

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyLedgerEntries_BusinessId_MembershipId",
                table: "LoyaltyLedgerEntries",
                columns: new[] { "BusinessId", "MembershipId" });

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyLedgerEntries_BusinessId_OrderId_MembershipId",
                table: "LoyaltyLedgerEntries",
                columns: new[] { "BusinessId", "OrderId", "MembershipId" });

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyLedgerEntries_BusinessId_OriginEntryId_MembershipId",
                table: "LoyaltyLedgerEntries",
                columns: new[] { "BusinessId", "OriginEntryId", "MembershipId" });

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyMemberships_BusinessId_ProgramId_UserId",
                table: "LoyaltyMemberships",
                columns: new[] { "BusinessId", "ProgramId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyMemberships_BusinessId_RuleVersionId_ProgramId_Thres~",
                table: "LoyaltyMemberships",
                columns: new[] { "BusinessId", "RuleVersionId", "ProgramId", "Threshold" });

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyOperationReceipts_BusinessId_ActorId_Operation_Reque~",
                table: "LoyaltyOperationReceipts",
                columns: new[] { "BusinessId", "ActorId", "Operation", "RequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyOrders_BusinessId_ClientOrderId",
                table: "LoyaltyOrders",
                columns: new[] { "BusinessId", "ClientOrderId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyOrders_BusinessId_MembershipId",
                table: "LoyaltyOrders",
                columns: new[] { "BusinessId", "MembershipId" },
                unique: true,
                filter: "\"State\" = 0");

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyOrders_BusinessId_PointId",
                table: "LoyaltyOrders",
                columns: new[] { "BusinessId", "PointId" });

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyOrders_BusinessId_SelectedCouponId",
                table: "LoyaltyOrders",
                columns: new[] { "BusinessId", "SelectedCouponId" },
                unique: true,
                filter: "\"State\" = 0 AND \"SelectedCouponId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyOrders_BusinessId_SelectedCouponId_MembershipId",
                table: "LoyaltyOrders",
                columns: new[] { "BusinessId", "SelectedCouponId", "MembershipId" });

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyPaperTransfers_BusinessId_MembershipId",
                table: "LoyaltyPaperTransfers",
                columns: new[] { "BusinessId", "MembershipId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyPoints_ShopId",
                table: "LoyaltyPoints",
                column: "ShopId",
                unique: true,
                filter: "\"IsActive\" = true");

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyPrograms_BusinessId",
                table: "LoyaltyPrograms",
                column: "BusinessId",
                unique: true,
                filter: "\"Status\" IN (1, 2, 3)");

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyPrograms_BusinessId_CurrentRuleVersionId_Id",
                table: "LoyaltyPrograms",
                columns: new[] { "BusinessId", "CurrentRuleVersionId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyReviewCases_BusinessId_OrderId",
                table: "LoyaltyReviewCases",
                columns: new[] { "BusinessId", "OrderId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyRuleVersions_BusinessId_ProgramId_Number",
                table: "LoyaltyRuleVersions",
                columns: new[] { "BusinessId", "ProgramId", "Number" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_LoyaltyCampaigns_LoyaltyPrograms_BusinessId_ProgramId",
                table: "LoyaltyCampaigns",
                columns: new[] { "BusinessId", "ProgramId" },
                principalTable: "LoyaltyPrograms",
                principalColumns: new[] { "BusinessId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_LoyaltyCouponRestorations_LoyaltyCoupons_BusinessId_CouponId",
                table: "LoyaltyCouponRestorations",
                columns: new[] { "BusinessId", "CouponId" },
                principalTable: "LoyaltyCoupons",
                principalColumns: new[] { "BusinessId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_LoyaltyCouponRestorations_LoyaltyLedgerEntries_BusinessId_O~",
                table: "LoyaltyCouponRestorations",
                columns: new[] { "BusinessId", "OriginRedemptionId" },
                principalTable: "LoyaltyLedgerEntries",
                principalColumns: new[] { "BusinessId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_LoyaltyCoupons_LoyaltyMemberships_BusinessId_MembershipId_U~",
                table: "LoyaltyCoupons",
                columns: new[] { "BusinessId", "MembershipId", "UserId" },
                principalTable: "LoyaltyMemberships",
                principalColumns: new[] { "BusinessId", "Id", "UserId" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_LoyaltyCoupons_LoyaltyOrders_BusinessId_SourceOrderId_Membe~",
                table: "LoyaltyCoupons",
                columns: new[] { "BusinessId", "SourceOrderId", "MembershipId" },
                principalTable: "LoyaltyOrders",
                principalColumns: new[] { "BusinessId", "Id", "MembershipId" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_LoyaltyLedgerEntries_LoyaltyMemberships_BusinessId_Membersh~",
                table: "LoyaltyLedgerEntries",
                columns: new[] { "BusinessId", "MembershipId" },
                principalTable: "LoyaltyMemberships",
                principalColumns: new[] { "BusinessId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_LoyaltyLedgerEntries_LoyaltyOrders_BusinessId_OrderId_Membe~",
                table: "LoyaltyLedgerEntries",
                columns: new[] { "BusinessId", "OrderId", "MembershipId" },
                principalTable: "LoyaltyOrders",
                principalColumns: new[] { "BusinessId", "Id", "MembershipId" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_LoyaltyMemberships_LoyaltyPrograms_BusinessId_ProgramId",
                table: "LoyaltyMemberships",
                columns: new[] { "BusinessId", "ProgramId" },
                principalTable: "LoyaltyPrograms",
                principalColumns: new[] { "BusinessId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_LoyaltyMemberships_LoyaltyRuleVersions_BusinessId_RuleVersi~",
                table: "LoyaltyMemberships",
                columns: new[] { "BusinessId", "RuleVersionId", "ProgramId", "Threshold" },
                principalTable: "LoyaltyRuleVersions",
                principalColumns: new[] { "BusinessId", "Id", "ProgramId", "Threshold" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_LoyaltyPrograms_LoyaltyRuleVersions_BusinessId_CurrentRuleV~",
                table: "LoyaltyPrograms",
                columns: new[] { "BusinessId", "CurrentRuleVersionId", "Id" },
                principalTable: "LoyaltyRuleVersions",
                principalColumns: new[] { "BusinessId", "Id", "ProgramId" },
                onDelete: ReferentialAction.Restrict);
            migrationBuilder.Sql("""
                CREATE FUNCTION coffeepeek_loyalty_immutable_ledger() RETURNS trigger AS $$
                BEGIN
                    RAISE EXCEPTION 'Loyalty ledger is append-only' USING ERRCODE = '23514';
                END;
                $$ LANGUAGE plpgsql;
                CREATE TRIGGER loyalty_ledger_append_only
                BEFORE UPDATE OR DELETE ON "LoyaltyLedgerEntries"
                FOR EACH ROW EXECUTE FUNCTION coffeepeek_loyalty_immutable_ledger();
                CREATE TRIGGER loyalty_ledger_no_truncate BEFORE TRUNCATE ON "LoyaltyLedgerEntries"
                FOR EACH STATEMENT EXECUTE FUNCTION coffeepeek_loyalty_immutable_ledger();
                """);

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM "LoyaltyBusinesses") OR
                    EXISTS (SELECT 1 FROM "LoyaltyPoints") OR
                    EXISTS (SELECT 1 FROM "LoyaltyPrograms") OR
                    EXISTS (SELECT 1 FROM "LoyaltyRuleVersions") OR
                    EXISTS (SELECT 1 FROM "LoyaltyMemberships") OR
                    EXISTS (SELECT 1 FROM "LoyaltyCampaigns") OR
                    EXISTS (SELECT 1 FROM "LoyaltyOrders") OR
                    EXISTS (SELECT 1 FROM "LoyaltyCoupons") OR
                    EXISTS (SELECT 1 FROM "LoyaltyLedgerEntries") OR
                    EXISTS (SELECT 1 FROM "LoyaltyPaperTransfers") OR
                    EXISTS (SELECT 1 FROM "LoyaltyReviewCases") OR
                    EXISTS (SELECT 1 FROM "LoyaltyCouponRestorations") OR
                    EXISTS (SELECT 1 FROM "LoyaltyOperationReceipts") OR
                    EXISTS (SELECT 1 FROM "LoyaltyOrderSnapshots") THEN
                        RAISE EXCEPTION 'Loyalty data exists; disable writes instead of destructive rollback';
                    END IF;
                END $$;
                DROP TRIGGER loyalty_ledger_no_truncate ON "LoyaltyLedgerEntries";
                DROP TRIGGER loyalty_ledger_append_only ON "LoyaltyLedgerEntries";
                DROP FUNCTION coffeepeek_loyalty_immutable_ledger();
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_LoyaltyCampaigns_LoyaltyPrograms_BusinessId_ProgramId",
                table: "LoyaltyCampaigns");

            migrationBuilder.DropForeignKey(
                name: "FK_LoyaltyMemberships_LoyaltyPrograms_BusinessId_ProgramId",
                table: "LoyaltyMemberships");

            migrationBuilder.DropForeignKey(
                name: "FK_LoyaltyRuleVersions_LoyaltyPrograms_BusinessId_ProgramId",
                table: "LoyaltyRuleVersions");

            migrationBuilder.DropForeignKey(
                name: "FK_LoyaltyOrders_LoyaltyCoupons_BusinessId_SelectedCouponId_Me~",
                table: "LoyaltyOrders");

            migrationBuilder.DropTable(
                name: "LoyaltyCouponRestorations");

            migrationBuilder.DropTable(
                name: "LoyaltyOperationReceipts");

            migrationBuilder.DropTable(
                name: "LoyaltyOrderSnapshots");

            migrationBuilder.DropTable(
                name: "LoyaltyPaperTransfers");

            migrationBuilder.DropTable(
                name: "LoyaltyReviewCases");

            migrationBuilder.DropTable(
                name: "LoyaltyLedgerEntries");

            migrationBuilder.DropTable(
                name: "LoyaltyPrograms");

            migrationBuilder.DropTable(
                name: "LoyaltyCoupons");

            migrationBuilder.DropTable(
                name: "LoyaltyCampaigns");

            migrationBuilder.DropTable(
                name: "LoyaltyOrders");

            migrationBuilder.DropTable(
                name: "LoyaltyMemberships");

            migrationBuilder.DropTable(
                name: "LoyaltyPoints");

            migrationBuilder.DropTable(
                name: "LoyaltyRuleVersions");

            migrationBuilder.DropTable(
                name: "LoyaltyBusinesses");
        }
    }
}
