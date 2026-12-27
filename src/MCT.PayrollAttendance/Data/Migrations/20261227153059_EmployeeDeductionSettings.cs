using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MCT.PayrollAttendance.Data.Migrations
{
    /// <inheritdoc />
    public partial class EmployeeDeductionSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "taxable_income",
                table: "payroll_details",
                type: "numeric(15,2)",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "company_id",
                table: "employee_deductions",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "return_note",
                table: "employee_deductions",
                type: "character varying(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "returned_amount",
                table: "employee_deductions",
                type: "numeric(15,2)",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "returned_by",
                table: "employee_deductions",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "returned_on",
                table: "employee_deductions",
                type: "date",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "employee_deduction_settings",
                columns: table => new
                {
                    setting_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    employee_id = table.Column<long>(type: "bigint", nullable: false),
                    company_id = table.Column<long>(type: "bigint", nullable: false),
                    deduction_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    mode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    custom_amount = table.Column<decimal>(type: "numeric(15,2)", nullable: true),
                    updated_by = table.Column<long>(type: "bigint", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_employee_deduction_settings", x => x.setting_id);
                    table.CheckConstraint("ck_employee_deduction_settings_amount", "(mode = 'CUSTOM' AND custom_amount IS NOT NULL AND custom_amount > 0) OR (mode <> 'CUSTOM' AND custom_amount IS NULL)");
                    table.CheckConstraint("ck_employee_deduction_settings_mode", "mode IN ('COMPANY_RATE','CUSTOM','NOT_ENROLLED')");
                    table.CheckConstraint("ck_employee_deduction_settings_type", "deduction_type IN ('SSS','PHILHEALTH','PAGIBIG','TAX')");
                    table.ForeignKey(
                        name: "FK_employee_deduction_settings_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "company_id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_employee_deduction_settings_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_employee_deduction_settings_employees_updated_by",
                        column: x => x.updated_by,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "ix_employee_deductions_company_status",
                table: "employee_deductions",
                columns: new[] { "company_id", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_employee_deductions_returned_by",
                table: "employee_deductions",
                column: "returned_by");

            migrationBuilder.Sql(
                """
                -- Older databases limit the status with an unnamed rule that does not know RETURNED.
                DO $$
                DECLARE old RECORD;
                BEGIN
                    FOR old IN
                        SELECT conname FROM pg_constraint
                        WHERE contype = 'c' AND conrelid = 'employee_deductions'::regclass
                          AND pg_get_constraintdef(oid) LIKE '%status%'
                    LOOP
                        EXECUTE format('ALTER TABLE employee_deductions DROP CONSTRAINT %I', old.conname);
                    END LOOP;
                END $$;
                """);

            migrationBuilder.AddCheckConstraint(
                name: "ck_employee_deductions_status",
                table: "employee_deductions",
                sql: "status IN ('ACTIVE','SUSPENDED','PAID','CANCELLED','RETURNED')");

            migrationBuilder.CreateIndex(
                name: "IX_employee_deduction_settings_company_id",
                table: "employee_deduction_settings",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "IX_employee_deduction_settings_updated_by",
                table: "employee_deduction_settings",
                column: "updated_by");

            migrationBuilder.CreateIndex(
                name: "ux_employee_deduction_settings_type",
                table: "employee_deduction_settings",
                columns: new[] { "employee_id", "company_id", "deduction_type" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_employee_deductions_companies_company_id",
                table: "employee_deductions",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "company_id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_employee_deductions_employees_returned_by",
                table: "employee_deductions",
                column: "returned_by",
                principalTable: "employees",
                principalColumn: "employee_id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.Sql(
                """
                -- Supabase exposes public tables through its API; with RLS on and no policies only the app's owner role has access.
                ALTER TABLE employee_deduction_settings ENABLE ROW LEVEL SECURITY;
                """);

            migrationBuilder.Sql(
                """
                -- Settings for each regular employee in each company they are linked to.
                --   Unticked contribution: not enrolled. Ticked with 0: company rate. Ticked with an amount: that amount.
                --   Tax follows the tax table unless one company alone can use the typed amount.
                --   Someone with an active company is not enrolled through a closed one, so reopening it enrolls nobody twice.
                INSERT INTO employee_deduction_settings (employee_id, company_id, deduction_type, mode, custom_amount, created_at, updated_at)
                SELECT x.employee_id, x.company_id, x.deduction_type, x.mode, CASE WHEN x.mode = 'CUSTOM' THEN x.amount END, now(), now()
                FROM (
                    SELECT l.employee_id, l.company_id, t.deduction_type, t.amount,
                           CASE
                               WHEN t.deduction_type = 'TAX' THEN
                                   CASE WHEN COALESCE(t.ticked, FALSE) AND t.amount > 0
                                             AND ((l.active_links = 1 AND l.is_active) OR (l.active_links = 0 AND l.links = 1))
                                        THEN 'CUSTOM' ELSE 'COMPANY_RATE' END
                               WHEN NOT COALESCE(t.ticked, FALSE) OR (l.active_links > 0 AND NOT l.is_active) THEN 'NOT_ENROLLED'
                               WHEN t.amount > 0 THEN 'CUSTOM'
                               ELSE 'COMPANY_RATE'
                           END AS mode
                    FROM (
                        SELECT e.employee_id, c.company_id, c.is_active,
                               count(*) OVER (PARTITION BY e.employee_id) AS links,
                               count(*) FILTER (WHERE c.is_active) OVER (PARTITION BY e.employee_id) AS active_links
                        FROM employees e
                        JOIN employee_companies ec ON ec.employee_id = e.employee_id
                        JOIN companies c ON c.company_id = ec.company_id
                        WHERE e.role = 'EMPLOYEE') l
                    LEFT JOIN employee_benefits b ON b.employee_id = l.employee_id
                    CROSS JOIN LATERAL (VALUES
                        ('SSS', b.has_sss, b.sss_amount),
                        ('PHILHEALTH', b.has_philhealth, b.philhealth_amount),
                        ('PAGIBIG', b.has_pagibig, b.pagibig_amount),
                        ('TAX', b.has_withholding_tax, b.withholding_tax_amount)) AS t(deduction_type, ticked, amount)) x
                ON CONFLICT (employee_id, company_id, deduction_type) DO NOTHING;
                """);

            migrationBuilder.Sql(
                """
                -- The company that collects each loan: the one whose cutoff it starts in, else the last payroll that booked it,
                -- else the employee's first company. A loan with no match stays empty, is not deducted, and is on the review list.
                UPDATE employee_deductions d
                SET company_id = COALESCE(
                    (SELECT p.company_id FROM payroll_periods p WHERE p.payroll_period_id = d.first_deduction_period_id),
                    (SELECT pr.company_id
                     FROM deduction_schedules s
                     JOIN payroll_items i ON i.schedule_id = s.schedule_id
                     JOIN payroll_details pd ON pd.payroll_detail_id = i.payroll_detail_id
                     JOIN payrolls pr ON pr.payroll_id = pd.payroll_id
                     JOIN payroll_periods pp ON pp.payroll_period_id = pr.payroll_period_id
                     WHERE s.deduction_id = d.deduction_id
                     ORDER BY pp.start_date DESC, pr.payroll_id DESC
                     LIMIT 1),
                    (SELECT min(ec.company_id) FROM employee_companies ec WHERE ec.employee_id = d.employee_id))
                WHERE d.company_id IS NULL;
                """);

            migrationBuilder.Sql(
                """
                INSERT INTO payroll_item_types (item_code, item_name, category, frequency, is_active, created_at, updated_at)
                VALUES ('CASH_BOND', 'Cash Bond', 'DEDUCTION', 'EVERY_PERIOD', TRUE, now(), now())
                ON CONFLICT (item_code) DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DELETE FROM payroll_item_types t
                WHERE t.item_code = 'CASH_BOND' AND t.company_id IS NULL
                  AND NOT EXISTS (SELECT 1 FROM employee_deductions d WHERE d.item_type_id = t.item_type_id)
                  AND NOT EXISTS (SELECT 1 FROM payroll_items i WHERE i.item_type_id = t.item_type_id);
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_employee_deductions_companies_company_id",
                table: "employee_deductions");

            migrationBuilder.DropForeignKey(
                name: "FK_employee_deductions_employees_returned_by",
                table: "employee_deductions");

            migrationBuilder.DropTable(
                name: "employee_deduction_settings");

            migrationBuilder.DropIndex(
                name: "ix_employee_deductions_company_status",
                table: "employee_deductions");

            migrationBuilder.DropIndex(
                name: "IX_employee_deductions_returned_by",
                table: "employee_deductions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_employee_deductions_status",
                table: "employee_deductions");

            migrationBuilder.DropColumn(
                name: "taxable_income",
                table: "payroll_details");

            migrationBuilder.DropColumn(
                name: "company_id",
                table: "employee_deductions");

            migrationBuilder.DropColumn(
                name: "return_note",
                table: "employee_deductions");

            migrationBuilder.DropColumn(
                name: "returned_amount",
                table: "employee_deductions");

            migrationBuilder.DropColumn(
                name: "returned_by",
                table: "employee_deductions");

            migrationBuilder.DropColumn(
                name: "returned_on",
                table: "employee_deductions");
        }
    }
}
