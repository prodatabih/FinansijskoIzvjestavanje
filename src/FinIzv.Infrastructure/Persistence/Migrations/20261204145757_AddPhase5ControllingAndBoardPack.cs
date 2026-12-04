using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinIzv.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPhase5ControllingAndBoardPack : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CostCenter",
                table: "ledger_entries",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProfitCenter",
                table: "ledger_entries",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProjectCode",
                table: "ledger_entries",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "anomaly_reviews",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    FiscalPeriodId = table.Column<Guid>(type: "uuid", nullable: false),
                    AnomalyKey = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Comment = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ReviewedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReviewedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_anomaly_reviews", x => x.Id);
                    table.ForeignKey(
                        name: "FK_anomaly_reviews_fiscal_periods_FiscalPeriodId",
                        column: x => x.FiscalPeriodId,
                        principalTable: "fiscal_periods",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_anomaly_reviews_tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "budget_versions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    FiscalYear = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    VersionType = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ApprovedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ApprovedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_budget_versions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_budget_versions_tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "controlling_dimensions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    DimensionType = table.Column<int>(type: "integer", nullable: false),
                    Code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Headcount = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true),
                    IsOverheadCenter = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_controlling_dimensions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_controlling_dimensions_tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "kpi_threshold_configs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    MetricKey = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    HigherIsBetter = table.Column<bool>(type: "boolean", nullable: false),
                    GreenThreshold = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    YellowThreshold = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_kpi_threshold_configs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_kpi_threshold_configs_tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "management_pnl_rules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CategoryCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    CategoryLabel = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    AccountPrefix = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_management_pnl_rules", x => x.Id);
                    table.ForeignKey(
                        name: "FK_management_pnl_rules_tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "overhead_allocation_rules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    SourceCostCenter = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    SourceAccountPrefixes = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Method = table.Column<int>(type: "integer", nullable: false),
                    FixedWeightsJson = table.Column<string>(type: "text", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_overhead_allocation_rules", x => x.Id);
                    table.ForeignKey(
                        name: "FK_overhead_allocation_rules_tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "what_if_scenarios",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    FiscalPeriodId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ParametersJson = table.Column<string>(type: "text", nullable: false),
                    ResultSummaryJson = table.Column<string>(type: "text", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_what_if_scenarios", x => x.Id);
                    table.ForeignKey(
                        name: "FK_what_if_scenarios_fiscal_periods_FiscalPeriodId",
                        column: x => x.FiscalPeriodId,
                        principalTable: "fiscal_periods",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_what_if_scenarios_tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "budget_lines",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BudgetVersionId = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    TargetType = table.Column<int>(type: "integer", nullable: false),
                    TargetCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    TargetLabel = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    DimensionCode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    M01 = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    M02 = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    M03 = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    M04 = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    M05 = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    M06 = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    M07 = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    M08 = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    M09 = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    M10 = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    M11 = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    M12 = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_budget_lines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_budget_lines_budget_versions_BudgetVersionId",
                        column: x => x.BudgetVersionId,
                        principalTable: "budget_versions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ledger_entries_TenantId_FiscalPeriodId_PostingDate_AccountC~",
                table: "ledger_entries",
                columns: new[] { "TenantId", "FiscalPeriodId", "PostingDate", "AccountCode" });

            migrationBuilder.CreateIndex(
                name: "IX_ledger_entries_TenantId_FiscalPeriodId_ProfitCenter_CostCen~",
                table: "ledger_entries",
                columns: new[] { "TenantId", "FiscalPeriodId", "ProfitCenter", "CostCenter" });

            migrationBuilder.CreateIndex(
                name: "IX_anomaly_reviews_FiscalPeriodId",
                table: "anomaly_reviews",
                column: "FiscalPeriodId");

            migrationBuilder.CreateIndex(
                name: "IX_anomaly_reviews_TenantId_FiscalPeriodId_AnomalyKey",
                table: "anomaly_reviews",
                columns: new[] { "TenantId", "FiscalPeriodId", "AnomalyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_budget_lines_BudgetVersionId_TargetType_TargetCode_Dimensio~",
                table: "budget_lines",
                columns: new[] { "BudgetVersionId", "TargetType", "TargetCode", "DimensionCode" });

            migrationBuilder.CreateIndex(
                name: "IX_budget_lines_TenantId_BudgetVersionId",
                table: "budget_lines",
                columns: new[] { "TenantId", "BudgetVersionId" });

            migrationBuilder.CreateIndex(
                name: "IX_budget_versions_TenantId_FiscalYear_Name",
                table: "budget_versions",
                columns: new[] { "TenantId", "FiscalYear", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_controlling_dimensions_TenantId_DimensionType_Code",
                table: "controlling_dimensions",
                columns: new[] { "TenantId", "DimensionType", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_kpi_threshold_configs_TenantId_MetricKey",
                table: "kpi_threshold_configs",
                columns: new[] { "TenantId", "MetricKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_management_pnl_rules_TenantId_AccountPrefix",
                table: "management_pnl_rules",
                columns: new[] { "TenantId", "AccountPrefix" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_overhead_allocation_rules_TenantId_IsActive",
                table: "overhead_allocation_rules",
                columns: new[] { "TenantId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_what_if_scenarios_FiscalPeriodId",
                table: "what_if_scenarios",
                column: "FiscalPeriodId");

            migrationBuilder.CreateIndex(
                name: "IX_what_if_scenarios_TenantId_FiscalPeriodId_CreatedAt",
                table: "what_if_scenarios",
                columns: new[] { "TenantId", "FiscalPeriodId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "anomaly_reviews");

            migrationBuilder.DropTable(
                name: "budget_lines");

            migrationBuilder.DropTable(
                name: "controlling_dimensions");

            migrationBuilder.DropTable(
                name: "kpi_threshold_configs");

            migrationBuilder.DropTable(
                name: "management_pnl_rules");

            migrationBuilder.DropTable(
                name: "overhead_allocation_rules");

            migrationBuilder.DropTable(
                name: "what_if_scenarios");

            migrationBuilder.DropTable(
                name: "budget_versions");

            migrationBuilder.DropIndex(
                name: "IX_ledger_entries_TenantId_FiscalPeriodId_PostingDate_AccountC~",
                table: "ledger_entries");

            migrationBuilder.DropIndex(
                name: "IX_ledger_entries_TenantId_FiscalPeriodId_ProfitCenter_CostCen~",
                table: "ledger_entries");

            migrationBuilder.DropColumn(
                name: "CostCenter",
                table: "ledger_entries");

            migrationBuilder.DropColumn(
                name: "ProfitCenter",
                table: "ledger_entries");

            migrationBuilder.DropColumn(
                name: "ProjectCode",
                table: "ledger_entries");
        }
    }
}
