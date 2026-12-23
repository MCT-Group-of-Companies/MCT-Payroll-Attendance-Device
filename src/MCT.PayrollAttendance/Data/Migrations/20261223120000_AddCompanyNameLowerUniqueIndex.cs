using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MCT.PayrollAttendance.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCompanyNameLowerUniqueIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "CREATE UNIQUE INDEX IF NOT EXISTS ux_companies_name_lower ON companies (LOWER(company_name));");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS ux_companies_name_lower;");
        }
    }
}
