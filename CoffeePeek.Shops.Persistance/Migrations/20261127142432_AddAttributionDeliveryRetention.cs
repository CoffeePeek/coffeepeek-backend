using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeePeek.Shops.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class AddAttributionDeliveryRetention : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "ReceiptHash",
                table: "AttributionTouches",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(64)",
                oldMaxLength: 64);

            migrationBuilder.AddColumn<int>(
                name: "LastHttpStatus",
                table: "AttributionOutbox",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastOutcomeCode",
                table: "AttributionOutbox",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "LeaseToken",
                table: "AttributionOutbox",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PermissionBasis",
                table: "AttributionOutbox",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "PermissionRevision",
                table: "AttributionOutbox",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<Guid>(
                name: "RequestId",
                table: "AttributionOutbox",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TransportAttempts",
                table: "AttributionOutbox",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "FirstKnownSnapshotJson",
                table: "AccountAttributions",
                type: "jsonb",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AttributionTouches_ReceiptExpiresAtUtc",
                table: "AttributionTouches",
                column: "ReceiptExpiresAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_AttributionOutbox_CompletedAtUtc",
                table: "AttributionOutbox",
                column: "CompletedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_AttributionOutbox_CreatedAtUtc",
                table: "AttributionOutbox",
                column: "CreatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_AttributionOutbox_RequestId_State_NextAttemptAtUtc",
                table: "AttributionOutbox",
                columns: new[] { "RequestId", "State", "NextAttemptAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AttributionOutbox_State_LeaseUntilUtc_CreatedAtUtc",
                table: "AttributionOutbox",
                columns: new[] { "State", "LeaseUntilUtc", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AttributionClicks_ObservedAtUtc",
                table: "AttributionClicks",
                column: "ObservedAtUtc");

            // Prior core events were already permission-gated at creation. Freeze that observer authority.
            migrationBuilder.Sql("""
                UPDATE "AttributionOutbox" e SET "PermissionBasis" = CASE
                    WHEN e."PayloadJson"->'properties'->>'client_platform' = 'web' THEN 'browser_opt_in'
                    WHEN e."UserId" IS NOT NULL THEN 'account_preference' ELSE 'guest_opt_in' END,
                    "PermissionRevision" = o."PermissionRevision"
                FROM "AttributionObservers" o WHERE e."ObserverId" = o."Id";
                UPDATE "AccountAttributions" a SET "FirstKnownSnapshotJson" = jsonb_build_object(
                    'source', t."SourceJson", 'observedAtUtc', t."ObservedAtUtc", 'method', t."Method")
                FROM "AttributionTouches" t WHERE a."FirstKnownTouchId" = t."Id";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AttributionTouches_ReceiptExpiresAtUtc",
                table: "AttributionTouches");

            migrationBuilder.DropIndex(
                name: "IX_AttributionOutbox_CompletedAtUtc",
                table: "AttributionOutbox");

            migrationBuilder.DropIndex(
                name: "IX_AttributionOutbox_CreatedAtUtc",
                table: "AttributionOutbox");

            migrationBuilder.DropIndex(
                name: "IX_AttributionOutbox_RequestId_State_NextAttemptAtUtc",
                table: "AttributionOutbox");

            migrationBuilder.DropIndex(
                name: "IX_AttributionOutbox_State_LeaseUntilUtc_CreatedAtUtc",
                table: "AttributionOutbox");

            migrationBuilder.DropIndex(
                name: "IX_AttributionClicks_ObservedAtUtc",
                table: "AttributionClicks");

            migrationBuilder.DropColumn(
                name: "LastHttpStatus",
                table: "AttributionOutbox");

            migrationBuilder.DropColumn(
                name: "LastOutcomeCode",
                table: "AttributionOutbox");

            migrationBuilder.DropColumn(
                name: "LeaseToken",
                table: "AttributionOutbox");

            migrationBuilder.DropColumn(
                name: "PermissionBasis",
                table: "AttributionOutbox");

            migrationBuilder.DropColumn(
                name: "PermissionRevision",
                table: "AttributionOutbox");

            migrationBuilder.DropColumn(
                name: "RequestId",
                table: "AttributionOutbox");

            migrationBuilder.DropColumn(
                name: "TransportAttempts",
                table: "AttributionOutbox");

            migrationBuilder.DropColumn(
                name: "FirstKnownSnapshotJson",
                table: "AccountAttributions");

            // Unique non-credential tombstones: never turn multiple erased hashes into the same empty string.
            migrationBuilder.Sql("""
                UPDATE "AttributionTouches" SET "ReceiptHash" = upper(replace("Id"::text, '-', '') || replace("Id"::text, '-', ''))
                WHERE "ReceiptHash" IS NULL;
                """);
            migrationBuilder.AlterColumn<string>(
                name: "ReceiptHash",
                table: "AttributionTouches",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(64)",
                oldMaxLength: 64,
                oldNullable: true);
        }
    }
}
