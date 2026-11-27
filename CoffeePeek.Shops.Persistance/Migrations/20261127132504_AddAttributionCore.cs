using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeePeek.Shops.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class AddAttributionCore : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AcquisitionCampaigns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    State = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AcquisitionCampaigns", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AcquisitionPublishers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Source = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    ProfileUrl = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    State = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AcquisitionPublishers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AttributionAudit",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    ResourceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Action = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AttributionAudit", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AttributionConversionSnapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ConversionKind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    BusinessFactKeyHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    SnapshotJson = table.Column<string>(type: "jsonb", nullable: false),
                    ModelVersion = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AttributionConversionSnapshots", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AttributionIdempotency",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ObserverId = table.Column<Guid>(type: "uuid", nullable: true),
                    ScopeHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    RequestKey = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ProtectedResponse = table.Column<string>(type: "text", nullable: false),
                    StatusCode = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AttributionIdempotency", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AttributionObservers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: true),
                    SdkDistinctId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ContextJson = table.Column<string>(type: "jsonb", nullable: false),
                    PermissionBasis = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    PermissionRevision = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AllowedUntilUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RevokedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AttributionObservers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AttributionOutbox",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DeduplicationKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ObserverId = table.Column<Guid>(type: "uuid", nullable: true),
                    UserId = table.Column<Guid>(type: "uuid", nullable: true),
                    Event = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PayloadJson = table.Column<string>(type: "jsonb", nullable: false),
                    State = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    NextAttemptAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LeaseUntilUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AttributionOutbox", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AcquisitionLinks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Code = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    CanonicalPath = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    DestinationJson = table.Column<string>(type: "jsonb", nullable: false),
                    SourceJson = table.Column<string>(type: "jsonb", nullable: false),
                    Source = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CampaignId = table.Column<Guid>(type: "uuid", nullable: true),
                    PublisherAccountId = table.Column<Guid>(type: "uuid", nullable: true),
                    State = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    TrackingEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AcquisitionLinks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AcquisitionLinks_AcquisitionCampaigns_CampaignId",
                        column: x => x.CampaignId,
                        principalTable: "AcquisitionCampaigns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AcquisitionLinks_AcquisitionPublishers_PublisherAccountId",
                        column: x => x.PublisherAccountId,
                        principalTable: "AcquisitionPublishers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AcquisitionShares",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    LinkId = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AcquisitionShares", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AcquisitionShares_AcquisitionLinks_LinkId",
                        column: x => x.LinkId,
                        principalTable: "AcquisitionLinks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AttributionClicks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    LinkId = table.Column<Guid>(type: "uuid", nullable: false),
                    ObserverId = table.Column<Guid>(type: "uuid", nullable: false),
                    ObservedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AttributionClicks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AttributionClicks_AcquisitionLinks_LinkId",
                        column: x => x.LinkId,
                        principalTable: "AcquisitionLinks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AttributionClicks_AttributionObservers_ObserverId",
                        column: x => x.ObserverId,
                        principalTable: "AttributionObservers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AttributionTouches",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ObservationId = table.Column<Guid>(type: "uuid", nullable: false),
                    ObserverId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: true),
                    LinkId = table.Column<Guid>(type: "uuid", nullable: true),
                    ShareId = table.Column<Guid>(type: "uuid", nullable: true),
                    ClickId = table.Column<Guid>(type: "uuid", nullable: true),
                    SourceJson = table.Column<string>(type: "jsonb", nullable: false),
                    Method = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ReceiptHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ReceiptExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ObservedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ReceivedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ClaimedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AttributionTouches", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AttributionTouches_AcquisitionLinks_LinkId",
                        column: x => x.LinkId,
                        principalTable: "AcquisitionLinks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AttributionTouches_AcquisitionShares_ShareId",
                        column: x => x.ShareId,
                        principalTable: "AcquisitionShares",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_AttributionTouches_AttributionClicks_ClickId",
                        column: x => x.ClickId,
                        principalTable: "AttributionClicks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_AttributionTouches_AttributionObservers_ObserverId",
                        column: x => x.ObserverId,
                        principalTable: "AttributionObservers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AccountAttributions",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    FirstKnownTouchId = table.Column<Guid>(type: "uuid", nullable: true),
                    LastNonDirectTouchId = table.Column<Guid>(type: "uuid", nullable: true),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccountAttributions", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_AccountAttributions_AttributionTouches_FirstKnownTouchId",
                        column: x => x.FirstKnownTouchId,
                        principalTable: "AttributionTouches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_AccountAttributions_AttributionTouches_LastNonDirectTouchId",
                        column: x => x.LastNonDirectTouchId,
                        principalTable: "AttributionTouches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "AttributionInstallations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    InstallationId = table.Column<Guid>(type: "uuid", nullable: false),
                    ObserverId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: true),
                    TouchId = table.Column<Guid>(type: "uuid", nullable: true),
                    Platform = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    InstallChannel = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    FirstRunObserved = table.Column<bool>(type: "boolean", nullable: false),
                    ObservedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ReportedStoreInstallStartedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AttributionInstallations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AttributionInstallations_AttributionObservers_ObserverId",
                        column: x => x.ObserverId,
                        principalTable: "AttributionObservers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AttributionInstallations_AttributionTouches_TouchId",
                        column: x => x.TouchId,
                        principalTable: "AttributionTouches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AccountAttributions_FirstKnownTouchId",
                table: "AccountAttributions",
                column: "FirstKnownTouchId");

            migrationBuilder.CreateIndex(
                name: "IX_AccountAttributions_LastNonDirectTouchId",
                table: "AccountAttributions",
                column: "LastNonDirectTouchId");

            migrationBuilder.CreateIndex(
                name: "IX_AcquisitionCampaigns_Code",
                table: "AcquisitionCampaigns",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AcquisitionLinks_CampaignId",
                table: "AcquisitionLinks",
                column: "CampaignId");

            migrationBuilder.CreateIndex(
                name: "IX_AcquisitionLinks_Code",
                table: "AcquisitionLinks",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AcquisitionLinks_CreatedAtUtc_Id",
                table: "AcquisitionLinks",
                columns: new[] { "CreatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_AcquisitionLinks_PublisherAccountId",
                table: "AcquisitionLinks",
                column: "PublisherAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_AcquisitionPublishers_Source_State",
                table: "AcquisitionPublishers",
                columns: new[] { "Source", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_AcquisitionShares_LinkId",
                table: "AcquisitionShares",
                column: "LinkId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AcquisitionShares_OwnerUserId",
                table: "AcquisitionShares",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AttributionAudit_ResourceId_CreatedAtUtc",
                table: "AttributionAudit",
                columns: new[] { "ResourceId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AttributionClicks_LinkId_ObservedAtUtc",
                table: "AttributionClicks",
                columns: new[] { "LinkId", "ObservedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AttributionClicks_ObserverId",
                table: "AttributionClicks",
                column: "ObserverId");

            migrationBuilder.CreateIndex(
                name: "IX_AttributionConversionSnapshots_ConversionKind_BusinessFactK~",
                table: "AttributionConversionSnapshots",
                columns: new[] { "ConversionKind", "BusinessFactKeyHash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AttributionConversionSnapshots_UserId_OccurredAtUtc",
                table: "AttributionConversionSnapshots",
                columns: new[] { "UserId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AttributionIdempotency_ExpiresAtUtc",
                table: "AttributionIdempotency",
                column: "ExpiresAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_AttributionIdempotency_ScopeHash_RequestKey",
                table: "AttributionIdempotency",
                columns: new[] { "ScopeHash", "RequestKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AttributionInstallations_InstallationId",
                table: "AttributionInstallations",
                column: "InstallationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AttributionInstallations_ObservedAtUtc",
                table: "AttributionInstallations",
                column: "ObservedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_AttributionInstallations_ObserverId",
                table: "AttributionInstallations",
                column: "ObserverId");

            migrationBuilder.CreateIndex(
                name: "IX_AttributionInstallations_TouchId",
                table: "AttributionInstallations",
                column: "TouchId");

            migrationBuilder.CreateIndex(
                name: "IX_AttributionObservers_CreatedAtUtc",
                table: "AttributionObservers",
                column: "CreatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_AttributionObservers_TokenHash",
                table: "AttributionObservers",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AttributionObservers_UserId",
                table: "AttributionObservers",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_AttributionOutbox_DeduplicationKey",
                table: "AttributionOutbox",
                column: "DeduplicationKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AttributionOutbox_ObserverId",
                table: "AttributionOutbox",
                column: "ObserverId");

            migrationBuilder.CreateIndex(
                name: "IX_AttributionOutbox_State_NextAttemptAtUtc",
                table: "AttributionOutbox",
                columns: new[] { "State", "NextAttemptAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AttributionOutbox_UserId",
                table: "AttributionOutbox",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_AttributionTouches_ClickId",
                table: "AttributionTouches",
                column: "ClickId");

            migrationBuilder.CreateIndex(
                name: "IX_AttributionTouches_LinkId_ObservedAtUtc",
                table: "AttributionTouches",
                columns: new[] { "LinkId", "ObservedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AttributionTouches_ObserverId_ObservationId",
                table: "AttributionTouches",
                columns: new[] { "ObserverId", "ObservationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AttributionTouches_ReceiptHash",
                table: "AttributionTouches",
                column: "ReceiptHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AttributionTouches_ReceivedAtUtc",
                table: "AttributionTouches",
                column: "ReceivedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_AttributionTouches_ShareId",
                table: "AttributionTouches",
                column: "ShareId");

            migrationBuilder.CreateIndex(
                name: "IX_AttributionTouches_UserId_ObservedAtUtc",
                table: "AttributionTouches",
                columns: new[] { "UserId", "ObservedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AccountAttributions");

            migrationBuilder.DropTable(
                name: "AttributionAudit");

            migrationBuilder.DropTable(
                name: "AttributionConversionSnapshots");

            migrationBuilder.DropTable(
                name: "AttributionIdempotency");

            migrationBuilder.DropTable(
                name: "AttributionInstallations");

            migrationBuilder.DropTable(
                name: "AttributionOutbox");

            migrationBuilder.DropTable(
                name: "AttributionTouches");

            migrationBuilder.DropTable(
                name: "AcquisitionShares");

            migrationBuilder.DropTable(
                name: "AttributionClicks");

            migrationBuilder.DropTable(
                name: "AcquisitionLinks");

            migrationBuilder.DropTable(
                name: "AttributionObservers");

            migrationBuilder.DropTable(
                name: "AcquisitionCampaigns");

            migrationBuilder.DropTable(
                name: "AcquisitionPublishers");
        }
    }
}
