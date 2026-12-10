using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CoffeePeek.MediaService.Migrations
{
    /// <inheritdoc />
    public partial class AddCoffeeCutoutJobs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CoffeeCutoutBackfillRuns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RecipeVersion = table.Column<int>(type: "integer", nullable: false),
                    BatchSize = table.Column<int>(type: "integer", nullable: false),
                    Paused = table.Column<bool>(type: "boolean", nullable: false),
                    Cancelled = table.Column<bool>(type: "boolean", nullable: false),
                    ScanComplete = table.Column<bool>(type: "boolean", nullable: false),
                    AfterPhotoId = table.Column<Guid>(type: "uuid", nullable: true),
                    MissingPhotos = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoffeeCutoutBackfillRuns", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CoffeeCutoutJobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PhotoId = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceKey = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    RecipeVersion = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Priority = table.Column<int>(type: "integer", nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    LeaseToken = table.Column<Guid>(type: "uuid", nullable: true),
                    LeaseUntilUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    NextAttemptAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    StorageKey = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    Width = table.Column<int>(type: "integer", nullable: true),
                    Height = table.Column<int>(type: "integer", nullable: true),
                    QualityScore = table.Column<double>(type: "double precision", nullable: true),
                    FailureCode = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoffeeCutoutJobs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CoffeeCutoutJobs_Photos_PhotoId",
                        column: x => x.PhotoId,
                        principalTable: "Photos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CoffeeCutoutBackfillItems",
                columns: table => new
                {
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    PhotoId = table.Column<Guid>(type: "uuid", nullable: false),
                    JobId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductIds = table.Column<Guid[]>(type: "uuid[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoffeeCutoutBackfillItems", x => new { x.RunId, x.PhotoId });
                    table.ForeignKey(
                        name: "FK_CoffeeCutoutBackfillItems_CoffeeCutoutBackfillRuns_RunId",
                        column: x => x.RunId,
                        principalTable: "CoffeeCutoutBackfillRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CoffeeCutoutBackfillItems_CoffeeCutoutJobs_JobId",
                        column: x => x.JobId,
                        principalTable: "CoffeeCutoutJobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CoffeeCutoutBackfillItems_JobId",
                table: "CoffeeCutoutBackfillItems",
                column: "JobId");

            migrationBuilder.CreateIndex(
                name: "IX_CoffeeCutoutJobs_PhotoId_RecipeVersion",
                table: "CoffeeCutoutJobs",
                columns: new[] { "PhotoId", "RecipeVersion" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CoffeeCutoutJobs_Status_NextAttemptAtUtc_Priority",
                table: "CoffeeCutoutJobs",
                columns: new[] { "Status", "NextAttemptAtUtc", "Priority" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CoffeeCutoutBackfillItems");

            migrationBuilder.DropTable(
                name: "CoffeeCutoutBackfillRuns");

            migrationBuilder.DropTable(
                name: "CoffeeCutoutJobs");
        }
    }
}
