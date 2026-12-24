using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MCT.PayrollAttendance.Data.Migrations
{
    /// <inheritdoc />
    public partial class MultiCompanyWithholdingAndCode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                INSERT INTO employee_companies (employee_id, company_id, created_at)
                SELECT employee_id, company_id, NOW()
                FROM employees
                WHERE company_id IS NOT NULL
                ON CONFLICT (employee_id, company_id) DO NOTHING;
                """);

            migrationBuilder.Sql(
                """
                INSERT INTO employee_companies (employee_id, company_id, created_at)
                SELECT e.employee_id, c.company_id, NOW()
                FROM employees e
                CROSS JOIN companies c
                WHERE e.role = 'ADMIN'
                  AND c.is_active = TRUE
                  AND NOT EXISTS (
                      SELECT 1 FROM employee_companies ec WHERE ec.employee_id = e.employee_id
                  )
                ON CONFLICT (employee_id, company_id) DO NOTHING;
                """);

            migrationBuilder.Sql(
                """
                ALTER TABLE employees DROP CONSTRAINT IF EXISTS fk_employees_shift;
                ALTER TABLE employees DROP CONSTRAINT IF EXISTS "FK_employees_companies_company_id";
                ALTER TABLE employees DROP CONSTRAINT IF EXISTS fk_employees_company_id;
                DROP INDEX IF EXISTS ix_employees_company_status;
                DROP INDEX IF EXISTS ix_employees_company_shift;
                DROP INDEX IF EXISTS "IX_employees_employee_code";
                ALTER TABLE employees DROP CONSTRAINT IF EXISTS employees_employee_code_key;
                DROP INDEX IF EXISTS employees_employee_code_key;
                """);

            migrationBuilder.Sql(
                """
                UPDATE employees
                SET employee_code = UPPER(btrim(employee_code))
                WHERE employee_code <> UPPER(btrim(employee_code));
                """);

            migrationBuilder.Sql(
                "CREATE UNIQUE INDEX IF NOT EXISTS ux_employees_code_lower ON employees (LOWER(btrim(employee_code)));");

            migrationBuilder.DropColumn(
                name: "company_id",
                table: "employees");

            migrationBuilder.AddColumn<bool>(
                name: "has_withholding_tax",
                table: "employee_benefits",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "withholding_tax_amount",
                table: "employee_benefits",
                type: "numeric(15,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddCheckConstraint(
                name: "ck_employee_benefits_withholding_tax_amount",
                table: "employee_benefits",
                sql: "withholding_tax_amount >= 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS ux_employees_code_lower;");

            migrationBuilder.DropCheckConstraint(
                name: "ck_employee_benefits_withholding_tax_amount",
                table: "employee_benefits");

            migrationBuilder.DropColumn(
                name: "has_withholding_tax",
                table: "employee_benefits");

            migrationBuilder.DropColumn(
                name: "withholding_tax_amount",
                table: "employee_benefits");

            migrationBuilder.AddColumn<long>(
                name: "company_id",
                table: "employees",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_employees_company_status",
                table: "employees",
                columns: new[] { "company_id", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_employees_employee_code",
                table: "employees",
                column: "employee_code",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_employees_companies_company_id",
                table: "employees",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "company_id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.Sql(
                """
                UPDATE employees e
                SET company_id = sub.company_id
                FROM (
                    SELECT DISTINCT ON (employee_id) employee_id, company_id
                    FROM employee_companies
                    ORDER BY employee_id, created_at, company_id
                ) sub
                WHERE e.employee_id = sub.employee_id;
                """);
        }
    }
}
