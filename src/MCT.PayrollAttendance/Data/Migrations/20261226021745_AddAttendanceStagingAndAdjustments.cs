using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MCT.PayrollAttendance.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAttendanceStagingAndAdjustments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                DECLARE old RECORD;
                BEGIN
                    FOR old IN
                        SELECT conrelid::regclass AS on_table, conname
                        FROM pg_constraint
                        WHERE contype = 'c'
                          AND conname NOT LIKE 'ck\_%'
                          AND (
                              (conrelid = 'attendance_files'::regclass AND pg_get_constraintdef(oid) LIKE '%status%')
                              OR (conrelid = 'attendance_imports'::regclass AND pg_get_constraintdef(oid) LIKE '%status%')
                              OR (conrelid = 'attendance'::regclass AND pg_get_constraintdef(oid) LIKE '%attendance_status%')
                          )
                    LOOP
                        EXECUTE format('ALTER TABLE %s DROP CONSTRAINT %I', old.on_table, old.conname);
                    END LOOP;
                END $$;
                UPDATE attendance_files SET status = 'COMMITTED' WHERE status = 'UPLOADED';
                UPDATE attendance_imports SET status = 'VALID' WHERE status IN ('PENDING', 'COMMITTED');
                """);

            migrationBuilder.DropIndex(
                name: "IX_attendance_imports_attendance_file_id",
                table: "attendance_imports");

            migrationBuilder.DropIndex(
                name: "IX_attendance_files_company_id",
                table: "attendance_files");

            migrationBuilder.DropIndex(
                name: "IX_attendance_company_id",
                table: "attendance");

            migrationBuilder.DropIndex(
                name: "IX_attendance_employee_id_attendance_date",
                table: "attendance");

            migrationBuilder.AddColumn<decimal>(
                name: "daily_rate",
                table: "payroll_details",
                type: "numeric(15,2)",
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "status",
                table: "attendance_imports",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "VALID",
                oldClrType: typeof(string),
                oldType: "character varying(50)",
                oldMaxLength: 50);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "am_in",
                table: "attendance_imports",
                type: "time without time zone",
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "am_out",
                table: "attendance_imports",
                type: "time without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "conflict_resolution",
                table: "attendance_imports",
                type: "character varying(25)",
                maxLength: 25,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_excluded",
                table: "attendance_imports",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "ot_in",
                table: "attendance_imports",
                type: "time without time zone",
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "ot_out",
                table: "attendance_imports",
                type: "time without time zone",
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "pm_in",
                table: "attendance_imports",
                type: "time without time zone",
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "pm_out",
                table: "attendance_imports",
                type: "time without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "raw_employee_name",
                table: "attendance_imports",
                type: "character varying(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "remarks",
                table: "attendance_imports",
                type: "character varying(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "source_sheet",
                table: "attendance_imports",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "updated_at",
                table: "attendance_imports",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<long>(
                name: "updated_by",
                table: "attendance_imports",
                type: "bigint",
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "status",
                table: "attendance_files",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "DRAFT",
                oldClrType: typeof(string),
                oldType: "character varying(50)",
                oldMaxLength: 50);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "committed_at",
                table: "attendance_files",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "committed_by",
                table: "attendance_files",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "committed_row_count",
                table: "attendance_files",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "compression",
                table: "attendance_files",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "GZIP");

            migrationBuilder.AddColumn<string>(
                name: "content_type",
                table: "attendance_files",
                type: "character varying(120)",
                maxLength: 120,
                nullable: false,
                defaultValue: "application/octet-stream");

            migrationBuilder.AddColumn<bool>(
                name: "duplicate_override",
                table: "attendance_files",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "extracted_row_count",
                table: "attendance_files",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "file_hash",
                table: "attendance_files",
                type: "char(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "original_size_bytes",
                table: "attendance_files",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "storage_bucket",
                table: "attendance_files",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "storage_path",
                table: "attendance_files",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "stored_size_bytes",
                table: "attendance_files",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "attendance_file_id",
                table: "attendance",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "ot_in",
                table: "attendance",
                type: "time without time zone",
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "ot_out",
                table: "attendance",
                type: "time without time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "reconciled_from_projected",
                table: "attendance",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "attendance_adjustment_details",
                columns: table => new
                {
                    adjustment_id = table.Column<long>(type: "bigint", nullable: false),
                    source_attendance_id = table.Column<long>(type: "bigint", nullable: true),
                    attendance_date = table.Column<DateOnly>(type: "date", nullable: false),
                    original_days_worked = table.Column<decimal>(type: "numeric(3,2)", nullable: false),
                    corrected_days_worked = table.Column<decimal>(type: "numeric(3,2)", nullable: false),
                    original_overtime_hours = table.Column<decimal>(type: "numeric(7,2)", nullable: false),
                    corrected_overtime_hours = table.Column<decimal>(type: "numeric(7,2)", nullable: false),
                    original_undertime_hours = table.Column<decimal>(type: "numeric(7,2)", nullable: false),
                    corrected_undertime_hours = table.Column<decimal>(type: "numeric(7,2)", nullable: false),
                    original_late_minutes = table.Column<int>(type: "integer", nullable: false),
                    corrected_late_minutes = table.Column<int>(type: "integer", nullable: false),
                    original_night_minutes = table.Column<int>(type: "integer", nullable: false),
                    corrected_night_minutes = table.Column<int>(type: "integer", nullable: false),
                    voided_by = table.Column<long>(type: "bigint", nullable: true),
                    voided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    void_reason = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_attendance_adjustment_details", x => x.adjustment_id);
                    table.ForeignKey(
                        name: "FK_attendance_adjustment_details_attendance_source_attendance_~",
                        column: x => x.source_attendance_id,
                        principalTable: "attendance",
                        principalColumn: "attendance_id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_attendance_adjustment_details_employees_voided_by",
                        column: x => x.voided_by,
                        principalTable: "employees",
                        principalColumn: "employee_id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_attendance_adjustment_details_payroll_adjustments_adjustmen~",
                        column: x => x.adjustment_id,
                        principalTable: "payroll_adjustments",
                        principalColumn: "adjustment_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.Sql("ALTER TABLE attendance_adjustment_details ENABLE ROW LEVEL SECURITY;");

            migrationBuilder.CreateIndex(
                name: "ix_attendance_imports_file_row",
                table: "attendance_imports",
                columns: new[] { "attendance_file_id", "row_number" });

            migrationBuilder.CreateIndex(
                name: "IX_attendance_imports_updated_by",
                table: "attendance_imports",
                column: "updated_by");

            migrationBuilder.AddCheckConstraint(
                name: "ck_attendance_imports_conflict_resolution",
                table: "attendance_imports",
                sql: "conflict_resolution IS NULL OR conflict_resolution IN ('OVERWRITE','KEEP','RECONCILE_PROJECTED')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_attendance_imports_status",
                table: "attendance_imports",
                sql: "status IN ('VALID','WARNING_CONFLICT','WARNING_INCOMPLETE','WARNING_NAME_MATCH','ERROR','EXCLUDED')");

            migrationBuilder.CreateIndex(
                name: "IX_attendance_files_committed_by",
                table: "attendance_files",
                column: "committed_by");

            migrationBuilder.CreateIndex(
                name: "ix_attendance_files_company_hash",
                table: "attendance_files",
                columns: new[] { "company_id", "file_hash" });

            migrationBuilder.CreateIndex(
                name: "ix_attendance_files_company_period",
                table: "attendance_files",
                columns: new[] { "company_id", "payroll_period_id", "uploaded_at" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_attendance_files_compression",
                table: "attendance_files",
                sql: "compression IN ('GZIP','NONE')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_attendance_files_status",
                table: "attendance_files",
                sql: "status IN ('DRAFT','COMMITTED','CANCELLED')");

            migrationBuilder.CreateIndex(
                name: "IX_attendance_attendance_file_id",
                table: "attendance",
                column: "attendance_file_id");

            migrationBuilder.CreateIndex(
                name: "ix_attendance_company_date",
                table: "attendance",
                columns: new[] { "company_id", "attendance_date" });

            migrationBuilder.CreateIndex(
                name: "ux_attendance_employee_company_date",
                table: "attendance",
                columns: new[] { "employee_id", "company_id", "attendance_date" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_attendance_status",
                table: "attendance",
                sql: "attendance_status IN ('PRESENT','ABSENT','HALF_DAY','OVERTIME_ONLY','UNCONFIRMED')");

            migrationBuilder.CreateIndex(
                name: "ix_attendance_adjustment_details_date",
                table: "attendance_adjustment_details",
                columns: new[] { "attendance_date", "adjustment_id" });

            migrationBuilder.CreateIndex(
                name: "IX_attendance_adjustment_details_source_attendance_id",
                table: "attendance_adjustment_details",
                column: "source_attendance_id");

            migrationBuilder.CreateIndex(
                name: "IX_attendance_adjustment_details_voided_by",
                table: "attendance_adjustment_details",
                column: "voided_by");

            migrationBuilder.AddForeignKey(
                name: "FK_attendance_attendance_files_attendance_file_id",
                table: "attendance",
                column: "attendance_file_id",
                principalTable: "attendance_files",
                principalColumn: "attendance_file_id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_attendance_files_employees_committed_by",
                table: "attendance_files",
                column: "committed_by",
                principalTable: "employees",
                principalColumn: "employee_id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_attendance_imports_employees_updated_by",
                table: "attendance_imports",
                column: "updated_by",
                principalTable: "employees",
                principalColumn: "employee_id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_attendance_attendance_files_attendance_file_id",
                table: "attendance");

            migrationBuilder.DropForeignKey(
                name: "FK_attendance_files_employees_committed_by",
                table: "attendance_files");

            migrationBuilder.DropForeignKey(
                name: "FK_attendance_imports_employees_updated_by",
                table: "attendance_imports");

            migrationBuilder.DropTable(
                name: "attendance_adjustment_details");

            migrationBuilder.DropIndex(
                name: "ix_attendance_imports_file_row",
                table: "attendance_imports");

            migrationBuilder.DropIndex(
                name: "IX_attendance_imports_updated_by",
                table: "attendance_imports");

            migrationBuilder.DropCheckConstraint(
                name: "ck_attendance_imports_conflict_resolution",
                table: "attendance_imports");

            migrationBuilder.DropCheckConstraint(
                name: "ck_attendance_imports_status",
                table: "attendance_imports");

            migrationBuilder.DropIndex(
                name: "IX_attendance_files_committed_by",
                table: "attendance_files");

            migrationBuilder.DropIndex(
                name: "ix_attendance_files_company_hash",
                table: "attendance_files");

            migrationBuilder.DropIndex(
                name: "ix_attendance_files_company_period",
                table: "attendance_files");

            migrationBuilder.DropCheckConstraint(
                name: "ck_attendance_files_compression",
                table: "attendance_files");

            migrationBuilder.DropCheckConstraint(
                name: "ck_attendance_files_status",
                table: "attendance_files");

            migrationBuilder.DropIndex(
                name: "IX_attendance_attendance_file_id",
                table: "attendance");

            migrationBuilder.DropIndex(
                name: "ix_attendance_company_date",
                table: "attendance");

            migrationBuilder.DropIndex(
                name: "ux_attendance_employee_company_date",
                table: "attendance");

            migrationBuilder.DropCheckConstraint(
                name: "ck_attendance_status",
                table: "attendance");

            migrationBuilder.DropColumn(
                name: "daily_rate",
                table: "payroll_details");

            migrationBuilder.DropColumn(
                name: "am_in",
                table: "attendance_imports");

            migrationBuilder.DropColumn(
                name: "am_out",
                table: "attendance_imports");

            migrationBuilder.DropColumn(
                name: "conflict_resolution",
                table: "attendance_imports");

            migrationBuilder.DropColumn(
                name: "is_excluded",
                table: "attendance_imports");

            migrationBuilder.DropColumn(
                name: "ot_in",
                table: "attendance_imports");

            migrationBuilder.DropColumn(
                name: "ot_out",
                table: "attendance_imports");

            migrationBuilder.DropColumn(
                name: "pm_in",
                table: "attendance_imports");

            migrationBuilder.DropColumn(
                name: "pm_out",
                table: "attendance_imports");

            migrationBuilder.DropColumn(
                name: "raw_employee_name",
                table: "attendance_imports");

            migrationBuilder.DropColumn(
                name: "remarks",
                table: "attendance_imports");

            migrationBuilder.DropColumn(
                name: "source_sheet",
                table: "attendance_imports");

            migrationBuilder.DropColumn(
                name: "updated_at",
                table: "attendance_imports");

            migrationBuilder.DropColumn(
                name: "updated_by",
                table: "attendance_imports");

            migrationBuilder.DropColumn(
                name: "committed_at",
                table: "attendance_files");

            migrationBuilder.DropColumn(
                name: "committed_by",
                table: "attendance_files");

            migrationBuilder.DropColumn(
                name: "committed_row_count",
                table: "attendance_files");

            migrationBuilder.DropColumn(
                name: "compression",
                table: "attendance_files");

            migrationBuilder.DropColumn(
                name: "content_type",
                table: "attendance_files");

            migrationBuilder.DropColumn(
                name: "duplicate_override",
                table: "attendance_files");

            migrationBuilder.DropColumn(
                name: "extracted_row_count",
                table: "attendance_files");

            migrationBuilder.DropColumn(
                name: "file_hash",
                table: "attendance_files");

            migrationBuilder.DropColumn(
                name: "original_size_bytes",
                table: "attendance_files");

            migrationBuilder.DropColumn(
                name: "storage_bucket",
                table: "attendance_files");

            migrationBuilder.DropColumn(
                name: "storage_path",
                table: "attendance_files");

            migrationBuilder.DropColumn(
                name: "stored_size_bytes",
                table: "attendance_files");

            migrationBuilder.DropColumn(
                name: "attendance_file_id",
                table: "attendance");

            migrationBuilder.DropColumn(
                name: "ot_in",
                table: "attendance");

            migrationBuilder.DropColumn(
                name: "ot_out",
                table: "attendance");

            migrationBuilder.DropColumn(
                name: "reconciled_from_projected",
                table: "attendance");

            migrationBuilder.AlterColumn<string>(
                name: "status",
                table: "attendance_imports",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(50)",
                oldMaxLength: 50,
                oldDefaultValue: "VALID");

            migrationBuilder.AlterColumn<string>(
                name: "status",
                table: "attendance_files",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(50)",
                oldMaxLength: 50,
                oldDefaultValue: "DRAFT");

            migrationBuilder.CreateIndex(
                name: "IX_attendance_imports_attendance_file_id",
                table: "attendance_imports",
                column: "attendance_file_id");

            migrationBuilder.CreateIndex(
                name: "IX_attendance_files_company_id",
                table: "attendance_files",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "IX_attendance_company_id",
                table: "attendance",
                column: "company_id");

            migrationBuilder.CreateIndex(
                name: "IX_attendance_employee_id_attendance_date",
                table: "attendance",
                columns: new[] { "employee_id", "attendance_date" },
                unique: true);
        }
    }
}
