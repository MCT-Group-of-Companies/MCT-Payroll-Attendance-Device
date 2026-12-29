using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MCT.PayrollAttendance.Data.Migrations
{
    /// <summary>Lets a company add contributions besides SSS, PhilHealth, and Pag-IBIG. No saved data changes.</summary>
    public partial class CompanyContributions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                ALTER TABLE contribution_rates DROP CONSTRAINT IF EXISTS contribution_rates_contribution_type_check;
                ALTER TABLE contribution_rates ADD CONSTRAINT contribution_rates_contribution_type_check
                    CHECK (company_id IS NOT NULL OR contribution_type IN ('SSS','PHILHEALTH','PAGIBIG'));

                ALTER TABLE payroll_item_rules DROP CONSTRAINT IF EXISTS payroll_item_rules_calc_method_check;
                ALTER TABLE payroll_item_rules ADD CONSTRAINT payroll_item_rules_calc_method_check
                    CHECK (calc_method IN ('FIXED','PERCENT_BASIC','RATE_TABLE'));
                """);
        }

        /// <summary>Fails while a company still has its own contributions, so none is lost without notice.</summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                ALTER TABLE contribution_rates DROP CONSTRAINT IF EXISTS contribution_rates_contribution_type_check;
                ALTER TABLE contribution_rates ADD CONSTRAINT contribution_rates_contribution_type_check
                    CHECK (contribution_type IN ('SSS','PHILHEALTH','PAGIBIG'));

                ALTER TABLE payroll_item_rules DROP CONSTRAINT IF EXISTS payroll_item_rules_calc_method_check;
                ALTER TABLE payroll_item_rules ADD CONSTRAINT payroll_item_rules_calc_method_check
                    CHECK (calc_method IN ('FIXED','PERCENT_BASIC'));
                """);
        }
    }
}
