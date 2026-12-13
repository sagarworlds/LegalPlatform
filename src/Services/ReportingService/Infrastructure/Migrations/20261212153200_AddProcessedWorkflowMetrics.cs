using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReportingService.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddProcessedWorkflowMetrics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ProcessedWorkflowMetrics",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkflowInstanceId = table.Column<Guid>(type: "uuid", nullable: false),
                    MetricName = table.Column<string>(type: "text", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProcessedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProcessedWorkflowMetrics", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MetricAggregates_TenantId_MetricName",
                table: "MetricAggregates",
                columns: new[] { "TenantId", "MetricName" });

            migrationBuilder.CreateIndex(
                name: "IX_ProcessedWorkflowMetrics_WorkflowInstanceId_MetricName",
                table: "ProcessedWorkflowMetrics",
                columns: new[] { "WorkflowInstanceId", "MetricName" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProcessedWorkflowMetrics");

            migrationBuilder.DropIndex(
                name: "IX_MetricAggregates_TenantId_MetricName",
                table: "MetricAggregates");
        }
    }
}
