using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MCT.PayrollAttendance.Data.Migrations
{
    /// <inheritdoc />
    public partial class MergeMultiCompanyAndDailyShifts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_payroll_settings_setting_key_effective_from",
                table: "payroll_settings");

            migrationBuilder.DropIndex(
                name: "IX_payroll_periods_period_year_period_month_cutoff",
                table: "payroll_periods");

            migrationBuilder.AddColumn<long>(
                name: "company_id",
                table: "tax_brackets",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "company_id",
                table: "payroll_settings",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "company_id",
                table: "payroll_periods",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "company_id",
                table: "payroll_item_types",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "basic_earned",
                table: "payroll_details",
                type: "numeric(15,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "manual_edits",
                table: "payroll_details",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<short>(
                name: "rest_days",
                table: "employees",
                type: "smallint",
                nullable: false,
                defaultValue: (short)65);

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

            migrationBuilder.AddColumn<long>(
                name: "company_id",
                table: "contribution_rates",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "am_in",
                table: "attendance",
                type: "time without time zone",
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "am_out",
                table: "attendance",
                type: "time without time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "night_minutes",
                table: "attendance",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "pm_in",
                table: "attendance",
                type: "time without time zone",
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "pm_out",
                table: "attendance",
                type: "time without time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "scheduled_minutes",
                table: "attendance",
                type: "integer",
                nullable: false,
                defaultValue: 480);

            migrationBuilder.CreateTable(
                name: "holidays",
                columns: table => new
                {
                    holiday_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    company_id = table.Column<long>(type: "bigint", nullable: false),
                    holiday_date = table.Column<DateOnly>(type: "date", nullable: false),
                    holiday_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    holiday_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_holidays", x => x.holiday_id);
                    table.CheckConstraint("ck_holidays_type", "holiday_type IN ('REGULAR','SPECIAL')");
                    table.ForeignKey(
                        name: "FK_holidays_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "company_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "payroll_item_rules",
                columns: table => new
                {
                    rule_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    company_id = table.Column<long>(type: "bigint", nullable: false),
                    item_type_id = table.Column<long>(type: "bigint", nullable: false),
                    frequency = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    calc_method = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(15,4)", nullable: false),
                    eligibility = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    is_taxable = table.Column<bool>(type: "boolean", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    effective_to = table.Column<DateOnly>(type: "date", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payroll_item_rules", x => x.rule_id);
                    table.CheckConstraint("ck_payroll_item_rules_eligibility", "eligibility IN ('ALL','SELECTED')");
                    table.ForeignKey(
                        name: "FK_payroll_item_rules_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "company_id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_payroll_item_rules_payroll_item_types_item_type_id",
                        column: x => x.item_type_id,
                        principalTable: "payroll_item_types",
                        principalColumn: "item_type_id",
                        onDelete: ReferentialAction.Cascade);
                });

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

            migrationBuilder.CreateTable(
                name: "payroll_item_rule_employees",
                columns: table => new
                {
                    rule_id = table.Column<long>(type: "bigint", nullable: false),
                    employee_id = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payroll_item_rule_employees", x => new { x.rule_id, x.employee_id });
                    table.ForeignKey(
                        name: "FK_payroll_item_rule_employees_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_payroll_item_rule_employees_payroll_item_rules_rule_id",
                        column: x => x.rule_id,
                        principalTable: "payroll_item_rules",
                        principalColumn: "rule_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_tax_brackets_company_id",
                table: "tax_brackets",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "IX_payroll_settings_company_id_setting_key_effective_from",
                table: "payroll_settings",
                columns: new[] { "company_id", "setting_key", "effective_from" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_payroll_periods_company_id_period_year_period_month_cutoff",
                table: "payroll_periods",
                columns: new[] { "company_id", "period_year", "period_month", "cutoff" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_payroll_item_types_company_id",
                table: "payroll_item_types",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_employees_shift",
                table: "employees",
                column: "shift_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_employee_salaries_salary_type",
                table: "employee_salaries",
                sql: "salary_type = 'DAILY'");

            migrationBuilder.CreateIndex(
                name: "IX_contribution_rates_company_id",
                table: "contribution_rates",
                column: "company_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_attendance_scheduled_minutes",
                table: "attendance",
                sql: "scheduled_minutes BETWEEN 60 AND 1440");

            migrationBuilder.CreateIndex(
                name: "IX_holidays_company_id_holiday_date",
                table: "holidays",
                columns: new[] { "company_id", "holiday_date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_payroll_item_rule_employees_employee_id",
                table: "payroll_item_rule_employees",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "IX_payroll_item_rules_company_id_item_type_id_effective_from",
                table: "payroll_item_rules",
                columns: new[] { "company_id", "item_type_id", "effective_from" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_payroll_item_rules_item_type_id",
                table: "payroll_item_rules",
                column: "item_type_id");

            migrationBuilder.CreateIndex(
                name: "ux_shifts_company_default",
                table: "shifts",
                column: "company_id",
                unique: true,
                filter: "is_default");

            migrationBuilder.AddForeignKey(
                name: "FK_contribution_rates_companies_company_id",
                table: "contribution_rates",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "company_id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_employees_shift",
                table: "employees",
                column: "shift_id",
                principalTable: "shifts",
                principalColumn: "shift_id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_payroll_item_types_companies_company_id",
                table: "payroll_item_types",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "company_id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_payroll_periods_companies_company_id",
                table: "payroll_periods",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "company_id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_payroll_settings_companies_company_id",
                table: "payroll_settings",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "company_id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_tax_brackets_companies_company_id",
                table: "tax_brackets",
                column: "company_id",
                principalTable: "companies",
                principalColumn: "company_id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_contribution_rates_companies_company_id",
                table: "contribution_rates");

            migrationBuilder.DropForeignKey(
                name: "fk_employees_shift",
                table: "employees");

            migrationBuilder.DropForeignKey(
                name: "FK_payroll_item_types_companies_company_id",
                table: "payroll_item_types");

            migrationBuilder.DropForeignKey(
                name: "FK_payroll_periods_companies_company_id",
                table: "payroll_periods");

            migrationBuilder.DropForeignKey(
                name: "FK_payroll_settings_companies_company_id",
                table: "payroll_settings");

            migrationBuilder.DropForeignKey(
                name: "FK_tax_brackets_companies_company_id",
                table: "tax_brackets");

            migrationBuilder.DropTable(
                name: "holidays");

            migrationBuilder.DropTable(
                name: "payroll_item_rule_employees");

            migrationBuilder.DropTable(
                name: "shifts");

            migrationBuilder.DropTable(
                name: "payroll_item_rules");

            migrationBuilder.DropIndex(
                name: "IX_tax_brackets_company_id",
                table: "tax_brackets");

            migrationBuilder.DropIndex(
                name: "IX_payroll_settings_company_id_setting_key_effective_from",
                table: "payroll_settings");

            migrationBuilder.DropIndex(
                name: "IX_payroll_periods_company_id_period_year_period_month_cutoff",
                table: "payroll_periods");

            migrationBuilder.DropIndex(
                name: "IX_payroll_item_types_company_id",
                table: "payroll_item_types");

            migrationBuilder.DropIndex(
                name: "ix_employees_shift",
                table: "employees");

            migrationBuilder.DropCheckConstraint(
                name: "ck_employee_salaries_salary_type",
                table: "employee_salaries");

            migrationBuilder.DropIndex(
                name: "IX_contribution_rates_company_id",
                table: "contribution_rates");

            migrationBuilder.DropCheckConstraint(
                name: "ck_attendance_scheduled_minutes",
                table: "attendance");

            migrationBuilder.DropColumn(
                name: "company_id",
                table: "tax_brackets");

            migrationBuilder.DropColumn(
                name: "company_id",
                table: "payroll_settings");

            migrationBuilder.DropColumn(
                name: "company_id",
                table: "payroll_periods");

            migrationBuilder.DropColumn(
                name: "company_id",
                table: "payroll_item_types");

            migrationBuilder.DropColumn(
                name: "basic_earned",
                table: "payroll_details");

            migrationBuilder.DropColumn(
                name: "manual_edits",
                table: "payroll_details");

            migrationBuilder.DropColumn(
                name: "rest_days",
                table: "employees");

            migrationBuilder.DropColumn(
                name: "shift_id",
                table: "employees");

            migrationBuilder.DropColumn(
                name: "company_id",
                table: "contribution_rates");

            migrationBuilder.DropColumn(
                name: "am_in",
                table: "attendance");

            migrationBuilder.DropColumn(
                name: "am_out",
                table: "attendance");

            migrationBuilder.DropColumn(
                name: "night_minutes",
                table: "attendance");

            migrationBuilder.DropColumn(
                name: "pm_in",
                table: "attendance");

            migrationBuilder.DropColumn(
                name: "pm_out",
                table: "attendance");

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

            migrationBuilder.CreateIndex(
                name: "IX_payroll_settings_setting_key_effective_from",
                table: "payroll_settings",
                columns: new[] { "setting_key", "effective_from" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_payroll_periods_period_year_period_month_cutoff",
                table: "payroll_periods",
                columns: new[] { "period_year", "period_month", "cutoff" },
                unique: true);
        }
    }
}
