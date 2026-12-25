using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CaseService.Migrations
{
    /// <inheritdoc />
    public partial class CaseNumbersIgnoreCaseAndListIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Cases_TenantId_CaseNumber",
                table: "Cases");

            migrationBuilder.AddColumn<string>(
                name: "NormalizedCaseNumber",
                table: "Cases",
                type: "text",
                nullable: false,
                defaultValue: "");

            // Existing rows get the form the domain class computes, before uniqueness is enforced on it. Rows that differ
            // only by letter case or surrounding space stop the migration here: rename one of them and start again.
            migrationBuilder.Sql("""UPDATE "Cases" SET "NormalizedCaseNumber" = upper(btrim("CaseNumber", E' \t\r\n'));""");

            migrationBuilder.CreateIndex(
                name: "IX_Cases_TenantId_NormalizedCaseNumber",
                table: "Cases",
                columns: new[] { "TenantId", "NormalizedCaseNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Cases_TenantId_StartDate",
                table: "Cases",
                columns: new[] { "TenantId", "StartDate" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Cases_TenantId_NormalizedCaseNumber",
                table: "Cases");

            migrationBuilder.DropIndex(
                name: "IX_Cases_TenantId_StartDate",
                table: "Cases");

            migrationBuilder.DropColumn(
                name: "NormalizedCaseNumber",
                table: "Cases");

            migrationBuilder.CreateIndex(
                name: "IX_Cases_TenantId_CaseNumber",
                table: "Cases",
                columns: new[] { "TenantId", "CaseNumber" },
                unique: true);
        }
    }
}
