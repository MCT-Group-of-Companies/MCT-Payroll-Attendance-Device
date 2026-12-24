using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MCT.PayrollAttendance.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddDailyPayAndShifts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "shift_id",
                table: "employees",
                type: "bigint",
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "salary_type",
                table: "employee_salaries",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "DAILY",
                oldClrType: typeof(string),
                oldType: "character varying(50)",
                oldMaxLength: 50);

            migrationBuilder.AddColumn<int>(
                name: "scheduled_minutes",
                table: "attendance",
                type: "integer",
                nullable: false,
                defaultValue: 480);

            migrationBuilder.CreateTable(
                name: "shifts",
                columns: table => new
                {
                    shift_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    company_id = table.Column<long>(type: "bigint", nullable: false),
                    shift_name = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    start_minute = table.Column<int>(type: "integer", nullable: false),
                    end_minute = table.Column<int>(type: "integer", nullable: false),
                    break_start_minute = table.Column<int>(type: "integer", nullable: false),
                    break_minutes = table.Column<int>(type: "integer", nullable: false),
                    is_default = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_shifts", x => x.shift_id);
                    table.UniqueConstraint("ak_shifts_company_shift", x => new { x.company_id, x.shift_id });
                    table.CheckConstraint("ck_shifts_break", "break_minutes BETWEEN 0 AND 180");
                    table.CheckConstraint("ck_shifts_times", "start_minute BETWEEN 0 AND 1439 AND end_minute BETWEEN 0 AND 1439 AND break_start_minute BETWEEN 0 AND 1439 AND start_minute <> end_minute");
                    table.ForeignKey(
                        name: "FK_shifts_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "company_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ux_shifts_company_default",
                table: "shifts",
                column: "company_id",
                unique: true,
                filter: "is_default");

            // Same steps as docs/migrations/v9_to_v10_daily_pay_and_shifts.sql. The constraints below need the converted rows.
            migrationBuilder.Sql("""
                -- A setting as the app reads it: the company's own value first, then the shared one, then the app's default.
                CREATE OR REPLACE FUNCTION pg_temp.v10_setting(for_company BIGINT, setting TEXT, on_date DATE, fallback NUMERIC) RETURNS NUMERIC AS $$
                    SELECT COALESCE((
                        SELECT CASE WHEN btrim(s.setting_value) ~ '^[0-9]+(\.[0-9]+)?$' THEN btrim(s.setting_value)::numeric END
                        FROM payroll_settings s
                        WHERE s.setting_key = setting
                          AND (s.company_id = for_company OR s.company_id IS NULL)
                          AND s.effective_from <= on_date
                          AND (s.effective_to IS NULL OR s.effective_to >= on_date)
                        ORDER BY (s.company_id IS NOT NULL) DESC, s.effective_from DESC
                        LIMIT 1), fallback)
                $$ LANGUAGE sql STABLE;

                CREATE UNIQUE INDEX ux_shifts_company_name ON shifts (company_id, lower(shift_name));
                ALTER TABLE shifts ENABLE ROW LEVEL SECURITY;

                -- 2. "Shift 1" for each company, made from the shift times in effect today.
                DO $$
                DECLARE
                    today        DATE := (now() AT TIME ZONE 'Asia/Manila')::date;
                    c            RECORD;
                    shift_start  INTEGER;
                    shift_end    INTEGER;
                    rest_start   INTEGER;
                    rest_length  INTEGER;
                    full_length  INTEGER;
                    rest_offset  INTEGER;
                BEGIN
                    FOR c IN SELECT company_id, company_name FROM companies co
                             WHERE NOT EXISTS (SELECT 1 FROM shifts s WHERE s.company_id = co.company_id)
                             ORDER BY company_id
                    LOOP
                        shift_start := pg_temp.v10_setting(c.company_id, 'shift_start', today, 480);
                        shift_end   := pg_temp.v10_setting(c.company_id, 'shift_end', today, 1020);
                        rest_start  := pg_temp.v10_setting(c.company_id, 'break_start', today, 720);
                        rest_length := pg_temp.v10_setting(c.company_id, 'break_minutes', today, 60);
                        IF shift_start = shift_end THEN
                            RAISE EXCEPTION 'Company "%" (id %) has a shift that starts and ends at the same time. Correct its shift times in Payroll Configuration, then run this again.',
                                c.company_name, c.company_id;
                        END IF;

                        full_length := (shift_end - shift_start + 1440) % 1440;
                        rest_offset := (rest_start - shift_start + 1440) % 1440;
                        IF rest_length > 0 AND (rest_offset = 0 OR rest_offset + rest_length >= full_length) THEN
                            RAISE NOTICE 'Company "%" (id %): the break is outside the shift, so Shift 1 has no unpaid break.', c.company_name, c.company_id;
                            rest_length := 0;
                        END IF;
                        IF full_length > 1080 OR full_length - rest_length < 60 THEN
                            RAISE EXCEPTION 'Company "%" (id %) has a shift longer than 18 hours or with less than 1 working hour. Correct its shift times in Payroll Configuration, then run this again.',
                                c.company_name, c.company_id;
                        END IF;

                        INSERT INTO shifts (company_id, shift_name, start_minute, end_minute, break_start_minute, break_minutes, is_default, created_at, updated_at)
                        VALUES (c.company_id, 'Shift 1', shift_start, shift_end, rest_start, rest_length, TRUE, now(), now());
                    END LOOP;
                END $$;

                UPDATE employees e
                SET shift_id = s.shift_id
                FROM shifts s
                WHERE s.company_id = e.company_id AND s.is_default AND e.role = 'EMPLOYEE' AND e.shift_id IS NULL;

                -- Days already recorded keep the hours per day their cutoff was using, so their hourly rate does not change.
                UPDATE attendance a
                SET scheduled_minutes = LEAST(1440, GREATEST(60, round(pg_temp.v10_setting(a.company_id, 'hours_per_day', d.cutoff_start, 8) * 60)))::integer
                FROM (
                    SELECT m.company_id, m.attendance_date,
                           CASE WHEN extract(day FROM m.attendance_date) <= m.first_end THEN m.month_start ELSE m.month_start + m.first_end END AS cutoff_start
                    FROM (
                        SELECT x.company_id, x.attendance_date, x.month_start,
                               pg_temp.v10_setting(x.company_id, 'first_cutoff_end_day', x.month_start, 15)::integer AS first_end
                        FROM (SELECT DISTINCT company_id, attendance_date, date_trunc('month', attendance_date)::date AS month_start FROM attendance) x
                    ) m
                ) d
                WHERE d.company_id = a.company_id AND d.attendance_date = a.attendance_date;

                -- 5. Allowances and deductions for monthly or daily staff go to the people who get them now.
                --    Must run before step 6, which removes the salary types this needs. No salary record counts as monthly, as in the app.
                INSERT INTO payroll_item_rule_employees (rule_id, employee_id)
                SELECT r.rule_id, e.employee_id
                FROM payroll_item_rules r
                JOIN employees e ON e.company_id = r.company_id AND e.role = 'EMPLOYEE'
                LEFT JOIN employee_salaries s ON s.employee_id = e.employee_id
                WHERE r.eligibility IN ('MONTHLY','DAILY') AND COALESCE(s.salary_type, 'MONTHLY') = r.eligibility
                ON CONFLICT DO NOTHING;
                UPDATE payroll_item_rules SET eligibility = 'SELECTED' WHERE eligibility IN ('MONTHLY','DAILY');

                -- 6. Everyone is paid by daily rate. The saved number stays the same.
                INSERT INTO audit_logs (employee_id, company_id, module, action, table_name, record_id, old_values, new_values, created_at)
                SELECT NULL, e.company_id, 'EMPLOYEE', 'UPDATE', 'employee_salaries', e.employee_id,
                       jsonb_build_object('salary_type', s.salary_type, 'basic_salary', s.basic_salary),
                       jsonb_build_object('salary_type', 'DAILY', 'basic_salary', s.basic_salary, 'reason', 'Database update v10: all pay is daily'),
                       now()
                FROM employee_salaries s
                JOIN employees e ON e.employee_id = s.employee_id
                WHERE s.salary_type = 'MONTHLY';
                UPDATE employee_salaries SET salary_type = 'DAILY' WHERE salary_type = 'MONTHLY';
                """);

            migrationBuilder.AddCheckConstraint(
                name: "ck_payroll_item_rules_eligibility",
                table: "payroll_item_rules",
                sql: "eligibility IN ('ALL','SELECTED')");

            migrationBuilder.CreateIndex(
                name: "ix_employees_company_shift",
                table: "employees",
                columns: new[] { "company_id", "shift_id" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_employee_salaries_salary_type",
                table: "employee_salaries",
                sql: "salary_type = 'DAILY'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_attendance_scheduled_minutes",
                table: "attendance",
                sql: "scheduled_minutes BETWEEN 60 AND 1440");

            migrationBuilder.AddForeignKey(
                name: "fk_employees_shift",
                table: "employees",
                columns: new[] { "company_id", "shift_id" },
                principalTable: "shifts",
                principalColumns: new[] { "company_id", "shift_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_employees_shift",
                table: "employees");

            migrationBuilder.DropTable(
                name: "shifts");

            migrationBuilder.DropCheckConstraint(
                name: "ck_payroll_item_rules_eligibility",
                table: "payroll_item_rules");

            migrationBuilder.DropIndex(
                name: "ix_employees_company_shift",
                table: "employees");

            migrationBuilder.DropCheckConstraint(
                name: "ck_employee_salaries_salary_type",
                table: "employee_salaries");

            migrationBuilder.DropCheckConstraint(
                name: "ck_attendance_scheduled_minutes",
                table: "attendance");

            migrationBuilder.DropColumn(
                name: "shift_id",
                table: "employees");

            migrationBuilder.DropColumn(
                name: "scheduled_minutes",
                table: "attendance");

            migrationBuilder.AlterColumn<string>(
                name: "salary_type",
                table: "employee_salaries",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(50)",
                oldMaxLength: 50,
                oldDefaultValue: "DAILY");
        }
    }
}
