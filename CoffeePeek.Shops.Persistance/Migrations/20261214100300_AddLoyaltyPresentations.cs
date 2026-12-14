using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeePeek.Shops.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class AddLoyaltyPresentations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LoyaltyPresentations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BusinessId = table.Column<Guid>(type: "uuid", nullable: false),
                    MembershipId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    RuleVersionId = table.Column<Guid>(type: "uuid", nullable: false),
                    MembershipRevision = table.Column<long>(type: "bigint", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    CouponId = table.Column<Guid>(type: "uuid", nullable: true),
                    Purpose = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RevokedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    OrderId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoyaltyPresentations", x => x.Id);
                    table.CheckConstraint("CK_LoyaltyPresentations_Values", "((\"Purpose\" = 'Accrual' AND \"CouponId\" IS NULL) OR (\"Purpose\" = 'Redeem' AND \"CouponId\" IS NOT NULL)) AND \"ExpiresAtUtc\" = \"CreatedAtUtc\" + interval '60 seconds' AND (\"OrderId\" IS NULL OR \"RevokedAtUtc\" IS NULL) AND length(\"TokenHash\") = 64");
                    table.ForeignKey(
                        name: "FK_LoyaltyPresentations_LoyaltyCoupons_BusinessId_CouponId_Mem~",
                        columns: x => new { x.BusinessId, x.CouponId, x.MembershipId },
                        principalTable: "LoyaltyCoupons",
                        principalColumns: new[] { "BusinessId", "Id", "MembershipId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoyaltyPresentations_LoyaltyMemberships_BusinessId_Membersh~",
                        columns: x => new { x.BusinessId, x.MembershipId, x.UserId },
                        principalTable: "LoyaltyMemberships",
                        principalColumns: new[] { "BusinessId", "Id", "UserId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LoyaltyPresentations_LoyaltyOrders_BusinessId_OrderId_Membe~",
                        columns: x => new { x.BusinessId, x.OrderId, x.MembershipId },
                        principalTable: "LoyaltyOrders",
                        principalColumns: new[] { "BusinessId", "Id", "MembershipId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyOrders_Id",
                table: "LoyaltyOrders",
                column: "Id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyPresentations_BusinessId_CouponId_MembershipId",
                table: "LoyaltyPresentations",
                columns: new[] { "BusinessId", "CouponId", "MembershipId" });

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyPresentations_BusinessId_MembershipId",
                table: "LoyaltyPresentations",
                columns: new[] { "BusinessId", "MembershipId" },
                unique: true,
                filter: "\"RevokedAtUtc\" IS NULL AND \"OrderId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyPresentations_BusinessId_MembershipId_UserId",
                table: "LoyaltyPresentations",
                columns: new[] { "BusinessId", "MembershipId", "UserId" });

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyPresentations_BusinessId_OrderId",
                table: "LoyaltyPresentations",
                columns: new[] { "BusinessId", "OrderId" },
                unique: true,
                filter: "\"OrderId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyPresentations_BusinessId_OrderId_MembershipId",
                table: "LoyaltyPresentations",
                columns: new[] { "BusinessId", "OrderId", "MembershipId" });

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyPresentations_BusinessId_UserId_RequestId",
                table: "LoyaltyPresentations",
                columns: new[] { "BusinessId", "UserId", "RequestId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LoyaltyPresentations_TokenHash",
                table: "LoyaltyPresentations",
                column: "TokenHash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM "LoyaltyPresentations") THEN
                        RAISE EXCEPTION 'Loyalty presentation data exists; disable API instead of destructive rollback';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropTable(
                name: "LoyaltyPresentations");

            migrationBuilder.DropIndex(
                name: "IX_LoyaltyOrders_Id",
                table: "LoyaltyOrders");
        }
    }
}
