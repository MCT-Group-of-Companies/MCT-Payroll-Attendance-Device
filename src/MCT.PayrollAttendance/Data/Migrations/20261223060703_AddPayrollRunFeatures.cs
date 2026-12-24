using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MCT.PayrollAttendance.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPayrollRunFeatures : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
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

            migrationBuilder.CreateIndex(
                name: "IX_holidays_company_id_holiday_date",
                table: "holidays",
                columns: new[] { "company_id", "holiday_date" },
                unique: true);

            // Built-in pay items. A database set up from the SQL scripts already has some of them.
            migrationBuilder.Sql("""
                INSERT INTO payroll_item_types (item_code, item_name, category, frequency, is_active, created_at, updated_at) VALUES
                    ('ALLOWANCE', 'Allowance', 'EARNING', 'EVERY_PERIOD', TRUE, now(), now()),
                    ('OVERTIME_PAY', 'Overtime Pay', 'EARNING', 'EVERY_PERIOD', TRUE, now(), now()),
                    ('HOLIDAY_PAY', 'Holiday Pay', 'EARNING', 'EVERY_PERIOD', TRUE, now(), now()),
                    ('REST_DAY_PAY', 'Rest Day Pay', 'EARNING', 'EVERY_PERIOD', TRUE, now(), now()),
                    ('NIGHT_DIFF', 'Night Differential', 'EARNING', 'EVERY_PERIOD', TRUE, now(), now()),
                    ('BONUS', 'Bonus / Adjustment', 'EARNING', 'EVERY_PERIOD', TRUE, now(), now()),
                    ('ADVANCE_PAY', 'Advance Pay', 'EARNING', 'EVERY_PERIOD', TRUE, now(), now()),
                    ('ADJUSTMENT_ADD', 'Adjustment (Increase)', 'EARNING', 'EVERY_PERIOD', TRUE, now(), now()),
                    ('ATTENDANCE_DED', 'Absence / Late / Undertime', 'DEDUCTION', 'EVERY_PERIOD', TRUE, now(), now()),
                    ('SSS_EE', 'SSS (Employee)', 'DEDUCTION', 'EVERY_PERIOD', TRUE, now(), now()),
                    ('PHILHEALTH_EE', 'PhilHealth (Employee)', 'DEDUCTION', 'EVERY_PERIOD', TRUE, now(), now()),
                    ('PAGIBIG_EE', 'Pag-IBIG (Employee)', 'DEDUCTION', 'EVERY_PERIOD', TRUE, now(), now()),
                    ('WITHHOLDING_TAX', 'Withholding Tax', 'DEDUCTION', 'EVERY_PERIOD', TRUE, now(), now()),
                    ('LOAN', 'Employee Loan', 'DEDUCTION', 'EVERY_PERIOD', TRUE, now(), now()),
                    ('CASH_ADVANCE', 'Cash Advance', 'DEDUCTION', 'EVERY_PERIOD', TRUE, now(), now()),
                    ('OTHER_DEDUCTION', 'Other Company Deduction', 'DEDUCTION', 'EVERY_PERIOD', TRUE, now(), now()),
                    ('ADJUSTMENT_DED', 'Adjustment (Decrease)', 'DEDUCTION', 'EVERY_PERIOD', TRUE, now(), now()),
                    ('SSS_ER', 'SSS (Employer)', 'EMPLOYER_CONTRIBUTION', 'EVERY_PERIOD', TRUE, now(), now()),
                    ('PHILHEALTH_ER', 'PhilHealth (Employer)', 'EMPLOYER_CONTRIBUTION', 'EVERY_PERIOD', TRUE, now(), now()),
                    ('PAGIBIG_ER', 'Pag-IBIG (Employer)', 'EMPLOYER_CONTRIBUTION', 'EVERY_PERIOD', TRUE, now(), now())
                ON CONFLICT (item_code) DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "holidays");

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
        }
    }
}
