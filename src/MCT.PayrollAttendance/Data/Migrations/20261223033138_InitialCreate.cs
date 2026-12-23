using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MCT.PayrollAttendance.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "companies",
                columns: table => new
                {
                    company_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    company_name = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_companies", x => x.company_id);
                });

            migrationBuilder.CreateTable(
                name: "contribution_rates",
                columns: table => new
                {
                    contribution_rate_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    contribution_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    salary_from = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    salary_to = table.Column<decimal>(type: "numeric(15,2)", nullable: true),
                    rate_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    employee_share = table.Column<decimal>(type: "numeric(15,4)", nullable: false),
                    employer_share = table.Column<decimal>(type: "numeric(15,4)", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    effective_to = table.Column<DateOnly>(type: "date", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_contribution_rates", x => x.contribution_rate_id);
                });

            migrationBuilder.CreateTable(
                name: "payroll_item_types",
                columns: table => new
                {
                    item_type_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    item_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    item_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    category = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    frequency = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payroll_item_types", x => x.item_type_id);
                });

            migrationBuilder.CreateTable(
                name: "payroll_periods",
                columns: table => new
                {
                    payroll_period_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    period_name = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    period_year = table.Column<short>(type: "smallint", nullable: false),
                    period_month = table.Column<short>(type: "smallint", nullable: false),
                    cutoff = table.Column<short>(type: "smallint", nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    end_date = table.Column<DateOnly>(type: "date", nullable: false),
                    pay_date = table.Column<DateOnly>(type: "date", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payroll_periods", x => x.payroll_period_id);
                });

            migrationBuilder.CreateTable(
                name: "payroll_settings",
                columns: table => new
                {
                    setting_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    setting_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    setting_value = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    description = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    effective_to = table.Column<DateOnly>(type: "date", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payroll_settings", x => x.setting_id);
                });

            migrationBuilder.CreateTable(
                name: "tax_brackets",
                columns: table => new
                {
                    tax_bracket_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    pay_basis = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    bracket_from = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    bracket_to = table.Column<decimal>(type: "numeric(15,2)", nullable: true),
                    base_tax = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    rate = table.Column<decimal>(type: "numeric(7,4)", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    effective_to = table.Column<DateOnly>(type: "date", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tax_brackets", x => x.tax_bracket_id);
                });

            migrationBuilder.CreateTable(
                name: "employees",
                columns: table => new
                {
                    employee_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    company_id = table.Column<long>(type: "bigint", nullable: true),
                    employee_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    employee_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    employee_email = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    department = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    role = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    auth_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    failed_login_attempts = table.Column<int>(type: "integer", nullable: false),
                    locked_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_login_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_employees", x => x.employee_id);
                    table.CheckConstraint("ck_employees_failed_login_attempts", "failed_login_attempts >= 0");
                    table.CheckConstraint("ck_employees_role_credentials", "(role = 'EMPLOYEE' AND auth_user_id IS NULL) OR (role IN ('ADMIN','SUPERVISOR') AND employee_email IS NOT NULL AND btrim(employee_email) <> '')");
                    table.ForeignKey(
                        name: "FK_employees_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "company_id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "attendance_files",
                columns: table => new
                {
                    attendance_file_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    company_id = table.Column<long>(type: "bigint", nullable: false),
                    payroll_period_id = table.Column<long>(type: "bigint", nullable: false),
                    file_name = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    uploaded_by = table.Column<long>(type: "bigint", nullable: true),
                    uploaded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_attendance_files", x => x.attendance_file_id);
                    table.ForeignKey(
                        name: "FK_attendance_files_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "company_id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_attendance_files_employees_uploaded_by",
                        column: x => x.uploaded_by,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_attendance_files_payroll_periods_payroll_period_id",
                        column: x => x.payroll_period_id,
                        principalTable: "payroll_periods",
                        principalColumn: "payroll_period_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "audit_logs",
                columns: table => new
                {
                    audit_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    employee_id = table.Column<long>(type: "bigint", nullable: true),
                    company_id = table.Column<long>(type: "bigint", nullable: true),
                    module = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    action = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    table_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    record_id = table.Column<long>(type: "bigint", nullable: true),
                    old_values = table.Column<string>(type: "jsonb", nullable: true),
                    new_values = table.Column<string>(type: "jsonb", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_audit_logs", x => x.audit_id);
                    table.ForeignKey(
                        name: "FK_audit_logs_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "company_id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_audit_logs_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "auth_sessions",
                columns: table => new
                {
                    session_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    employee_id = table.Column<long>(type: "bigint", nullable: false),
                    token_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    machine_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_activity_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_auth_sessions", x => x.session_id);
                    table.ForeignKey(
                        name: "FK_auth_sessions_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "employee_allowances",
                columns: table => new
                {
                    allowance_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    employee_id = table.Column<long>(type: "bigint", nullable: false),
                    item_type_id = table.Column<long>(type: "bigint", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    effective_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    remarks = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_employee_allowances", x => x.allowance_id);
                    table.ForeignKey(
                        name: "FK_employee_allowances_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_employee_allowances_payroll_item_types_item_type_id",
                        column: x => x.item_type_id,
                        principalTable: "payroll_item_types",
                        principalColumn: "item_type_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "employee_companies",
                columns: table => new
                {
                    employee_id = table.Column<long>(type: "bigint", nullable: false),
                    company_id = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_employee_companies", x => new { x.employee_id, x.company_id });
                    table.ForeignKey(
                        name: "FK_employee_companies_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "company_id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_employee_companies_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "employee_deductions",
                columns: table => new
                {
                    deduction_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    employee_id = table.Column<long>(type: "bigint", nullable: false),
                    item_type_id = table.Column<long>(type: "bigint", nullable: false),
                    total_amount = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    installment_amount = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    number_of_installments = table.Column<int>(type: "integer", nullable: false),
                    balance = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    date_issued = table.Column<DateOnly>(type: "date", nullable: false),
                    reference_period_id = table.Column<long>(type: "bigint", nullable: false),
                    first_deduction_period_id = table.Column<long>(type: "bigint", nullable: false),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    remarks = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true),
                    created_by = table.Column<long>(type: "bigint", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_employee_deductions", x => x.deduction_id);
                    table.ForeignKey(
                        name: "FK_employee_deductions_employees_created_by",
                        column: x => x.created_by,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_employee_deductions_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_employee_deductions_payroll_item_types_item_type_id",
                        column: x => x.item_type_id,
                        principalTable: "payroll_item_types",
                        principalColumn: "item_type_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_employee_deductions_payroll_periods_first_deduction_period_~",
                        column: x => x.first_deduction_period_id,
                        principalTable: "payroll_periods",
                        principalColumn: "payroll_period_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_employee_deductions_payroll_periods_reference_period_id",
                        column: x => x.reference_period_id,
                        principalTable: "payroll_periods",
                        principalColumn: "payroll_period_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "employee_salaries",
                columns: table => new
                {
                    salary_info_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    employee_id = table.Column<long>(type: "bigint", nullable: false),
                    salary_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    basic_salary = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_employee_salaries", x => x.salary_info_id);
                    table.ForeignKey(
                        name: "FK_employee_salaries_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "payrolls",
                columns: table => new
                {
                    payroll_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    company_id = table.Column<long>(type: "bigint", nullable: false),
                    payroll_period_id = table.Column<long>(type: "bigint", nullable: false),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    total_employees = table.Column<int>(type: "integer", nullable: false),
                    total_gross_salary = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    total_deductions = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    total_net_salary = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    total_employer_contribution = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    created_by = table.Column<long>(type: "bigint", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approved_by = table.Column<long>(type: "bigint", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    distributed_by = table.Column<long>(type: "bigint", nullable: true),
                    distributed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payrolls", x => x.payroll_id);
                    table.ForeignKey(
                        name: "FK_payrolls_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "company_id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_payrolls_employees_approved_by",
                        column: x => x.approved_by,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_payrolls_employees_created_by",
                        column: x => x.created_by,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_payrolls_employees_distributed_by",
                        column: x => x.distributed_by,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_payrolls_payroll_periods_payroll_period_id",
                        column: x => x.payroll_period_id,
                        principalTable: "payroll_periods",
                        principalColumn: "payroll_period_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "attendance_imports",
                columns: table => new
                {
                    import_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    attendance_file_id = table.Column<long>(type: "bigint", nullable: false),
                    row_number = table.Column<int>(type: "integer", nullable: false),
                    employee_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    attendance_date = table.Column<DateOnly>(type: "date", nullable: true),
                    days_worked = table.Column<decimal>(type: "numeric(3,2)", nullable: true),
                    overtime_hours = table.Column<decimal>(type: "numeric(7,2)", nullable: true),
                    undertime_hours = table.Column<decimal>(type: "numeric(7,2)", nullable: true),
                    matched_employee_id = table.Column<long>(type: "bigint", nullable: true),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    error_message = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_attendance_imports", x => x.import_id);
                    table.ForeignKey(
                        name: "FK_attendance_imports_attendance_files_attendance_file_id",
                        column: x => x.attendance_file_id,
                        principalTable: "attendance_files",
                        principalColumn: "attendance_file_id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_attendance_imports_employees_matched_employee_id",
                        column: x => x.matched_employee_id,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "deduction_schedules",
                columns: table => new
                {
                    schedule_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    deduction_id = table.Column<long>(type: "bigint", nullable: false),
                    payroll_period_id = table.Column<long>(type: "bigint", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_deduction_schedules", x => x.schedule_id);
                    table.ForeignKey(
                        name: "FK_deduction_schedules_employee_deductions_deduction_id",
                        column: x => x.deduction_id,
                        principalTable: "employee_deductions",
                        principalColumn: "deduction_id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_deduction_schedules_payroll_periods_payroll_period_id",
                        column: x => x.payroll_period_id,
                        principalTable: "payroll_periods",
                        principalColumn: "payroll_period_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payroll_details",
                columns: table => new
                {
                    payroll_detail_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    payroll_id = table.Column<long>(type: "bigint", nullable: false),
                    employee_id = table.Column<long>(type: "bigint", nullable: false),
                    basic_salary = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    total_allowances = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    total_overtime = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    total_other_earnings = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    gross_salary = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    total_deductions = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    net_salary = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payroll_details", x => x.payroll_detail_id);
                    table.ForeignKey(
                        name: "FK_payroll_details_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_payroll_details_payrolls_payroll_id",
                        column: x => x.payroll_id,
                        principalTable: "payrolls",
                        principalColumn: "payroll_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "attendance",
                columns: table => new
                {
                    attendance_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    employee_id = table.Column<long>(type: "bigint", nullable: false),
                    company_id = table.Column<long>(type: "bigint", nullable: false),
                    attendance_date = table.Column<DateOnly>(type: "date", nullable: false),
                    attendance_status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    is_projected = table.Column<bool>(type: "boolean", nullable: false),
                    days_worked = table.Column<decimal>(type: "numeric(3,2)", nullable: false),
                    overtime_hours = table.Column<decimal>(type: "numeric(7,2)", nullable: false),
                    undertime_hours = table.Column<decimal>(type: "numeric(7,2)", nullable: false),
                    late_minutes = table.Column<int>(type: "integer", nullable: false),
                    import_id = table.Column<long>(type: "bigint", nullable: true),
                    remarks = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true),
                    recorded_by = table.Column<long>(type: "bigint", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_attendance", x => x.attendance_id);
                    table.ForeignKey(
                        name: "FK_attendance_attendance_imports_import_id",
                        column: x => x.import_id,
                        principalTable: "attendance_imports",
                        principalColumn: "import_id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_attendance_companies_company_id",
                        column: x => x.company_id,
                        principalTable: "companies",
                        principalColumn: "company_id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_attendance_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_attendance_employees_recorded_by",
                        column: x => x.recorded_by,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "payroll_adjustments",
                columns: table => new
                {
                    adjustment_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    employee_id = table.Column<long>(type: "bigint", nullable: false),
                    origin_payroll_detail_id = table.Column<long>(type: "bigint", nullable: false),
                    adjustment_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    reason = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    applied_payroll_id = table.Column<long>(type: "bigint", nullable: true),
                    created_by = table.Column<long>(type: "bigint", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payroll_adjustments", x => x.adjustment_id);
                    table.ForeignKey(
                        name: "FK_payroll_adjustments_employees_created_by",
                        column: x => x.created_by,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_payroll_adjustments_employees_employee_id",
                        column: x => x.employee_id,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_payroll_adjustments_payroll_details_origin_payroll_detail_id",
                        column: x => x.origin_payroll_detail_id,
                        principalTable: "payroll_details",
                        principalColumn: "payroll_detail_id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_payroll_adjustments_payrolls_applied_payroll_id",
                        column: x => x.applied_payroll_id,
                        principalTable: "payrolls",
                        principalColumn: "payroll_id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "payroll_items",
                columns: table => new
                {
                    payroll_item_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    payroll_detail_id = table.Column<long>(type: "bigint", nullable: false),
                    item_type_id = table.Column<long>(type: "bigint", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(15,2)", nullable: false),
                    schedule_id = table.Column<long>(type: "bigint", nullable: true),
                    adjustment_id = table.Column<long>(type: "bigint", nullable: true),
                    remarks = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payroll_items", x => x.payroll_item_id);
                    table.ForeignKey(
                        name: "FK_payroll_items_deduction_schedules_schedule_id",
                        column: x => x.schedule_id,
                        principalTable: "deduction_schedules",
                        principalColumn: "schedule_id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_payroll_items_payroll_adjustments_adjustment_id",
                        column: x => x.adjustment_id,
                        principalTable: "payroll_adjustments",
                        principalColumn: "adjustment_id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_payroll_items_payroll_details_payroll_detail_id",
                        column: x => x.payroll_detail_id,
                        principalTable: "payroll_details",
                        principalColumn: "payroll_detail_id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_payroll_items_payroll_item_types_item_type_id",
                        column: x => x.item_type_id,
                        principalTable: "payroll_item_types",
                        principalColumn: "item_type_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_attendance_company_id",
                table: "attendance",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "IX_attendance_employee_id_attendance_date",
                table: "attendance",
                columns: new[] { "employee_id", "attendance_date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_attendance_import_id",
                table: "attendance",
                column: "import_id");

            migrationBuilder.CreateIndex(
                name: "IX_attendance_recorded_by",
                table: "attendance",
                column: "recorded_by");

            migrationBuilder.CreateIndex(
                name: "IX_attendance_files_company_id",
                table: "attendance_files",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "IX_attendance_files_payroll_period_id",
                table: "attendance_files",
                column: "payroll_period_id");

            migrationBuilder.CreateIndex(
                name: "IX_attendance_files_uploaded_by",
                table: "attendance_files",
                column: "uploaded_by");

            migrationBuilder.CreateIndex(
                name: "IX_attendance_imports_attendance_file_id",
                table: "attendance_imports",
                column: "attendance_file_id");

            migrationBuilder.CreateIndex(
                name: "IX_attendance_imports_matched_employee_id",
                table: "attendance_imports",
                column: "matched_employee_id");

            migrationBuilder.CreateIndex(
                name: "IX_audit_logs_company_id",
                table: "audit_logs",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "ix_audit_logs_employee",
                table: "audit_logs",
                columns: new[] { "employee_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_auth_sessions_employee_active",
                table: "auth_sessions",
                columns: new[] { "employee_id", "revoked_at", "expires_at" });

            migrationBuilder.CreateIndex(
                name: "ux_auth_sessions_token_hash",
                table: "auth_sessions",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_companies_company_name",
                table: "companies",
                column: "company_name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_deduction_schedules_deduction_id_payroll_period_id",
                table: "deduction_schedules",
                columns: new[] { "deduction_id", "payroll_period_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_deduction_schedules_payroll_period_id",
                table: "deduction_schedules",
                column: "payroll_period_id");

            migrationBuilder.CreateIndex(
                name: "IX_employee_allowances_employee_id",
                table: "employee_allowances",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "IX_employee_allowances_item_type_id",
                table: "employee_allowances",
                column: "item_type_id");

            migrationBuilder.CreateIndex(
                name: "IX_employee_companies_company_id",
                table: "employee_companies",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "IX_employee_deductions_created_by",
                table: "employee_deductions",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "IX_employee_deductions_employee_id",
                table: "employee_deductions",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "IX_employee_deductions_first_deduction_period_id",
                table: "employee_deductions",
                column: "first_deduction_period_id");

            migrationBuilder.CreateIndex(
                name: "IX_employee_deductions_item_type_id",
                table: "employee_deductions",
                column: "item_type_id");

            migrationBuilder.CreateIndex(
                name: "IX_employee_deductions_reference_period_id",
                table: "employee_deductions",
                column: "reference_period_id");

            migrationBuilder.CreateIndex(
                name: "IX_employee_salaries_employee_id",
                table: "employee_salaries",
                column: "employee_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_employees_company_status",
                table: "employees",
                columns: new[] { "company_id", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_employees_employee_code",
                table: "employees",
                column: "employee_code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_employees_auth_user_id",
                table: "employees",
                column: "auth_user_id",
                unique: true,
                filter: "auth_user_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_employees_email",
                table: "employees",
                column: "employee_email",
                unique: true,
                filter: "employee_email IS NOT NULL AND role IN ('ADMIN','SUPERVISOR')");

            migrationBuilder.CreateIndex(
                name: "IX_payroll_adjustments_applied_payroll_id",
                table: "payroll_adjustments",
                column: "applied_payroll_id");

            migrationBuilder.CreateIndex(
                name: "IX_payroll_adjustments_created_by",
                table: "payroll_adjustments",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "IX_payroll_adjustments_employee_id",
                table: "payroll_adjustments",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "IX_payroll_adjustments_origin_payroll_detail_id",
                table: "payroll_adjustments",
                column: "origin_payroll_detail_id");

            migrationBuilder.CreateIndex(
                name: "IX_payroll_details_employee_id",
                table: "payroll_details",
                column: "employee_id");

            migrationBuilder.CreateIndex(
                name: "IX_payroll_details_payroll_id_employee_id",
                table: "payroll_details",
                columns: new[] { "payroll_id", "employee_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_payroll_item_types_item_code",
                table: "payroll_item_types",
                column: "item_code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_payroll_items_adjustment_id",
                table: "payroll_items",
                column: "adjustment_id");

            migrationBuilder.CreateIndex(
                name: "IX_payroll_items_item_type_id",
                table: "payroll_items",
                column: "item_type_id");

            migrationBuilder.CreateIndex(
                name: "IX_payroll_items_payroll_detail_id",
                table: "payroll_items",
                column: "payroll_detail_id");

            migrationBuilder.CreateIndex(
                name: "IX_payroll_items_schedule_id",
                table: "payroll_items",
                column: "schedule_id");

            migrationBuilder.CreateIndex(
                name: "IX_payroll_periods_period_year_period_month_cutoff",
                table: "payroll_periods",
                columns: new[] { "period_year", "period_month", "cutoff" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_payroll_settings_setting_key_effective_from",
                table: "payroll_settings",
                columns: new[] { "setting_key", "effective_from" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_payrolls_approved_by",
                table: "payrolls",
                column: "approved_by");

            migrationBuilder.CreateIndex(
                name: "IX_payrolls_company_id_payroll_period_id",
                table: "payrolls",
                columns: new[] { "company_id", "payroll_period_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_payrolls_created_by",
                table: "payrolls",
                column: "created_by");

            migrationBuilder.CreateIndex(
                name: "IX_payrolls_distributed_by",
                table: "payrolls",
                column: "distributed_by");

            migrationBuilder.CreateIndex(
                name: "IX_payrolls_payroll_period_id",
                table: "payrolls",
                column: "payroll_period_id");

            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (
                        SELECT 1
                        FROM information_schema.tables
                        WHERE table_schema = 'auth' AND table_name = 'users'
                    ) AND NOT EXISTS (
                        SELECT 1
                        FROM pg_constraint
                        WHERE conname = 'fk_employees_auth_user_id'
                    ) THEN
                        ALTER TABLE employees
                            ADD CONSTRAINT fk_employees_auth_user_id
                            FOREIGN KEY (auth_user_id)
                            REFERENCES auth.users(id)
                            ON DELETE SET NULL;
                    END IF;
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE employees DROP CONSTRAINT IF EXISTS fk_employees_auth_user_id;");
            migrationBuilder.DropTable(
                name: "attendance");

            migrationBuilder.DropTable(
                name: "audit_logs");

            migrationBuilder.DropTable(
                name: "auth_sessions");

            migrationBuilder.DropTable(
                name: "contribution_rates");

            migrationBuilder.DropTable(
                name: "employee_allowances");

            migrationBuilder.DropTable(
                name: "employee_companies");

            migrationBuilder.DropTable(
                name: "employee_salaries");

            migrationBuilder.DropTable(
                name: "payroll_items");

            migrationBuilder.DropTable(
                name: "payroll_settings");

            migrationBuilder.DropTable(
                name: "tax_brackets");

            migrationBuilder.DropTable(
                name: "attendance_imports");

            migrationBuilder.DropTable(
                name: "deduction_schedules");

            migrationBuilder.DropTable(
                name: "payroll_adjustments");

            migrationBuilder.DropTable(
                name: "attendance_files");

            migrationBuilder.DropTable(
                name: "employee_deductions");

            migrationBuilder.DropTable(
                name: "payroll_details");

            migrationBuilder.DropTable(
                name: "payroll_item_types");

            migrationBuilder.DropTable(
                name: "payrolls");

            migrationBuilder.DropTable(
                name: "employees");

            migrationBuilder.DropTable(
                name: "payroll_periods");

            migrationBuilder.DropTable(
                name: "companies");
        }
    }
}
