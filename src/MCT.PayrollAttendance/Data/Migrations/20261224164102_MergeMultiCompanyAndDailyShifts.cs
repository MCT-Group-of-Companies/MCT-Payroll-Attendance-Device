using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MCT.PayrollAttendance.Data.Migrations
{
    /// <summary>
    /// Points each employee straight at a shift, now that an employee can belong to several companies. The other tables and
    /// columns of the two merged branches come from the earlier migrations, so they must not be created again here.
    /// </summary>
    public partial class MergeMultiCompanyAndDailyShifts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_employees_shift",
                table: "employees",
                column: "shift_id");

            migrationBuilder.AddForeignKey(
                name: "fk_employees_shift",
                table: "employees",
                column: "shift_id",
                principalTable: "shifts",
                principalColumn: "shift_id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_employees_shift",
                table: "employees");

            migrationBuilder.DropIndex(
                name: "ix_employees_shift",
                table: "employees");
        }
    }
}
