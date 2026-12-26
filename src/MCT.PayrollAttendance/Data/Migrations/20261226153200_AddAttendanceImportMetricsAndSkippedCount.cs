using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MCT.PayrollAttendance.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAttendanceImportMetricsAndSkippedCount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "late_minutes",
                table: "attendance_imports",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "skipped_row_count",
                table: "attendance_files",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddCheckConstraint(
                name: "ck_attendance_imports_late_minutes",
                table: "attendance_imports",
                sql: "late_minutes IS NULL OR late_minutes >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_attendance_files_skipped_row_count",
                table: "attendance_files",
                sql: "skipped_row_count >= 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_attendance_imports_late_minutes",
                table: "attendance_imports");

            migrationBuilder.DropCheckConstraint(
                name: "ck_attendance_files_skipped_row_count",
                table: "attendance_files");

            migrationBuilder.DropColumn(
                name: "late_minutes",
                table: "attendance_imports");

            migrationBuilder.DropColumn(
                name: "skipped_row_count",
                table: "attendance_files");
        }
    }
}
