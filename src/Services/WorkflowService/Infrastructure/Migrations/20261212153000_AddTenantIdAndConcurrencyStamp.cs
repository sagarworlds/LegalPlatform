using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WorkflowService.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddTenantIdAndConcurrencyStamp : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "TenantId",
                table: "WorkflowTemplates",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "ConcurrencyStamp",
                table: "WorkflowInstances",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowTemplates_TenantId",
                table: "WorkflowTemplates",
                column: "TenantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WorkflowTemplates_TenantId",
                table: "WorkflowTemplates");

            migrationBuilder.DropColumn(
                name: "TenantId",
                table: "WorkflowTemplates");

            migrationBuilder.DropColumn(
                name: "ConcurrencyStamp",
                table: "WorkflowInstances");
        }
    }
}
