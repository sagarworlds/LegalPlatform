using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OrganizationService.Migrations
{
    /// <inheritdoc />
    public partial class TenantIdsIgnoreCase : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Organizations_TenantId",
                table: "Organizations");

            migrationBuilder.AddColumn<string>(
                name: "NormalizedTenantId",
                table: "Organizations",
                type: "text",
                nullable: false,
                defaultValue: "");

            // Existing rows get the form the domain class computes, before uniqueness is enforced on it. Rows that differ
            // only by letter case or surrounding space stop the migration here: rename one of them and start again.
            migrationBuilder.Sql("""UPDATE "Organizations" SET "NormalizedTenantId" = upper(btrim("TenantId", E' \t\r\n'));""");

            migrationBuilder.CreateIndex(
                name: "IX_Organizations_NormalizedTenantId",
                table: "Organizations",
                column: "NormalizedTenantId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Organizations_NormalizedTenantId",
                table: "Organizations");

            migrationBuilder.DropColumn(
                name: "NormalizedTenantId",
                table: "Organizations");

            migrationBuilder.CreateIndex(
                name: "IX_Organizations_TenantId",
                table: "Organizations",
                column: "TenantId",
                unique: true);
        }
    }
}
