using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MCT.PayrollAttendance.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddEmployeeShiftWorkingDaysAndBenefits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_employees_email",
                table: "employees");

            migrationBuilder.AddColumn<DateOnly>(
                name: "date_hired",
                table: "employees",
                type: "date",
                nullable: false,
                defaultValueSql: "CURRENT_DATE");

            migrationBuilder.AddColumn<string>(
                name: "shift",
                table: "employees",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "MORNING");

            migrationBuilder.AddColumn<string>(
                name: "working_days",
                table: "employees",
                type: "char(7)",
                fixedLength: true,
                maxLength: 7,
                nullable: false,
                defaultValue: "0111110");

            migrationBuilder.CreateTable(
                name: "employee_benefits",
                columns: table => new
                {
                    benefit_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    employee_id = table.Column<long>(type: "bigint", nullable: false),
                    has_sss = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    sss_amount = table.Column<decimal>(type: "numeric(15,2)", nullable: false, defaultValue: 0m),
                    has_philhealth = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    philhealth_amount = table.Column<decimal>(type: "numeric(15,2)", nullable: false, defaultValue: 0m),
                    has_pagibig = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    pagibig_amount = table.Column<decimal>(type: "numeric(15,2)", nullable: false, defaultValue: 0m),
                    has_cash_bond = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    cash_bond_amount = table.Column<decimal>(type: "numeric(15,2)", nullable: false, defaultValue: 0m),
                    has_others = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    others_amount = table.Column<decimal>(type: "numeric(15,2)", nullable: false, defaultValue: 0m),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_employee_benefits", x => x.benefit_id);
                    table.CheckConstraint("ck_employee_benefits_cash_bond_amount", "cash_bond_amount >= 0");
                    table.CheckConstraint("ck_employee_benefits_others_amount", "others_amount >= 0");
                    table.CheckConstraint("ck_employee_benefits_pagibig_amount", "pagibig_amount >= 0");
                    table.CheckConstraint("ck_employee_benefits_philhealth_amount", "philhealth_amount >= 0");
                    table.CheckConstraint("ck_employee_benefits_sss_amount", "sss_amount >= 0");
                    table.ForeignKey(
                        name: "FK_employee_benefits_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_employees_shift",
                table: "employees",
                sql: "shift IN ('MORNING','NIGHT')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_employees_working_days",
                table: "employees",
                sql: "working_days ~ '^[01]{7}$' AND position('1' in working_days) > 0");

            migrationBuilder.CreateIndex(
                name: "IX_employee_benefits_employee_id",
                table: "employee_benefits",
                column: "employee_id",
                unique: true);

            migrationBuilder.Sql(
                "UPDATE employees SET date_hired = created_at::date WHERE created_at IS NOT NULL;");

            migrationBuilder.Sql(
                """
                INSERT INTO employee_benefits (employee_id, created_at, updated_at)
                SELECT employee_id, now(), now()
                FROM employees
                ON CONFLICT (employee_id) DO NOTHING;
                """);

            migrationBuilder.Sql(
                "CREATE UNIQUE INDEX IF NOT EXISTS ux_employees_email_all ON employees (LOWER(employee_email)) WHERE employee_email IS NOT NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS ux_employees_email_all;");

            migrationBuilder.DropTable(
                name: "employee_benefits");

            migrationBuilder.DropCheckConstraint(
                name: "ck_employees_shift",
                table: "employees");

            migrationBuilder.DropCheckConstraint(
                name: "ck_employees_working_days",
                table: "employees");

            migrationBuilder.DropColumn(
                name: "date_hired",
                table: "employees");

            migrationBuilder.DropColumn(
                name: "shift",
                table: "employees");

            migrationBuilder.DropColumn(
                name: "working_days",
                table: "employees");

            migrationBuilder.CreateIndex(
                name: "ux_employees_email",
                table: "employees",
                column: "employee_email",
                unique: true,
                filter: "employee_email IS NOT NULL AND role IN ('ADMIN','SUPERVISOR')");
        }
    }
}
