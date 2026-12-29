using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MCT.PayrollAttendance.Data.Migrations
{
    /// <inheritdoc />
    public partial class PayslipSnapshots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "company_name_snapshot",
                table: "payroll_details",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "employee_code_snapshot",
                table: "payroll_details",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "employee_name_snapshot",
                table: "payroll_details",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "shift_snapshot",
                table: "payroll_details",
                type: "text",
                nullable: true);

            migrationBuilder.Sql(
                """
                -- Payrolls that are already approved or released get the details as the records are today. The triggers are paused because
                -- they would block released rows and send approved payrolls back to review. Amounts and statuses must be the same after.
                DO $do$
                DECLARE
                    before_fill TEXT;
                    after_fill  TEXT;
                    fingerprint CONSTANT TEXT := $q$
                        SELECT md5(
                            (SELECT COALESCE(string_agg(concat_ws('|', payroll_id, status, total_employees, total_gross_salary, total_deductions,
                                                                  total_net_salary, total_employer_contribution, approved_at, distributed_at), ',' ORDER BY payroll_id), '')
                             FROM payrolls)
                            || '#' ||
                            (SELECT COALESCE(string_agg(concat_ws('|', payroll_detail_id, payroll_id, employee_id, basic_salary, gross_salary,
                                                                  total_deductions, net_salary), ',' ORDER BY payroll_detail_id), '')
                             FROM payroll_details)) $q$;
                BEGIN
                    LOCK TABLE payrolls, payroll_details IN SHARE ROW EXCLUSIVE MODE;
                    EXECUTE fingerprint INTO before_fill;

                    ALTER TABLE payroll_details DISABLE TRIGGER USER;
                    UPDATE payroll_details d
                    SET employee_code_snapshot = COALESCE(d.employee_code_snapshot, e.employee_code),
                        employee_name_snapshot = COALESCE(d.employee_name_snapshot, e.employee_name),
                        company_name_snapshot  = COALESCE(d.company_name_snapshot, c.company_name),
                        shift_snapshot         = COALESCE(d.shift_snapshot,
                                                          CASE WHEN upper(btrim(e.shift)) = 'NIGHT' THEN 'Night' ELSE 'Morning' END)
                    FROM payrolls p, employees e, companies c
                    WHERE p.payroll_id = d.payroll_id
                      AND e.employee_id = d.employee_id
                      AND c.company_id = p.company_id
                      AND p.status IN ('APPROVED','DISTRIBUTED')
                      AND (d.employee_code_snapshot IS NULL OR d.employee_name_snapshot IS NULL
                           OR d.company_name_snapshot IS NULL OR d.shift_snapshot IS NULL);
                    ALTER TABLE payroll_details ENABLE TRIGGER USER;

                    EXECUTE fingerprint INTO after_fill;
                    IF before_fill IS DISTINCT FROM after_fill THEN
                        RAISE EXCEPTION 'A payroll amount or status changed during the upgrade. Nothing was saved.';
                    END IF;
                END $do$;
                """);

            migrationBuilder.Sql(
                """
                -- The database refuses an approval whose payslip details are missing or out of date, and refuses to delete released pay.
                DO $do$
                BEGIN
                    IF to_regprocedure('guard_payroll()') IS NOT NULL THEN
                        EXECUTE $fn$
                CREATE OR REPLACE FUNCTION guard_payroll() RETURNS trigger AS $body$
                BEGIN
                    -- Released pay is kept for good, even when a company or person is being deleted.
                    IF TG_OP = 'DELETE' AND OLD.status <> 'DISTRIBUTED' AND current_setting('app.allow_cascade_delete', true) = 'on' THEN
                        RETURN OLD;
                    END IF;

                    IF TG_OP = 'UPDATE'
                       AND current_setting('app.allow_cascade_delete', true) = 'on'
                       AND NEW.status = OLD.status
                       AND NEW.total_employees = OLD.total_employees
                       AND NEW.total_gross_salary = OLD.total_gross_salary
                       AND NEW.total_deductions = OLD.total_deductions
                       AND NEW.total_net_salary = OLD.total_net_salary
                       AND NEW.total_employer_contribution = OLD.total_employer_contribution
                       AND NEW.approved_at IS NOT DISTINCT FROM OLD.approved_at
                       AND NEW.distributed_at IS NOT DISTINCT FROM OLD.distributed_at THEN
                        RETURN NEW;
                    END IF;

                    IF TG_OP = 'INSERT' THEN
                        IF NEW.status <> 'DRAFT' THEN
                            RAISE EXCEPTION 'A new payroll must start as DRAFT';
                        END IF;
                        RETURN NEW;
                    END IF;

                    IF OLD.status = 'DISTRIBUTED' THEN
                        RAISE EXCEPTION 'Payroll % is distributed and locked', OLD.payroll_id;
                    END IF;
                    IF TG_OP = 'DELETE' THEN
                        RETURN OLD;
                    END IF;

                    IF NEW.status <> OLD.status AND (OLD.status, NEW.status) NOT IN (
                           ('DRAFT','FOR_REVIEW'), ('FOR_REVIEW','APPROVED'),
                           ('APPROVED','FOR_REVIEW'), ('APPROVED','DISTRIBUTED')) THEN
                        RAISE EXCEPTION 'Invalid payroll status change: % -> %', OLD.status, NEW.status;
                    END IF;

                    IF NEW.status IN ('DRAFT','FOR_REVIEW') THEN      -- approval is invalidated (FR-PAY-013)
                        NEW.approved_by := NULL;
                        NEW.approved_at := NULL;
                    END IF;

                    -- The payslip prints the details saved with the payroll, so they must match the records at approval.
                    IF NEW.status = 'APPROVED' AND OLD.status <> 'APPROVED' AND EXISTS (
                           SELECT 1
                           FROM payroll_details d
                           JOIN employees e ON e.employee_id = d.employee_id
                           JOIN companies c ON c.company_id  = NEW.company_id
                           WHERE d.payroll_id = NEW.payroll_id
                             AND (d.employee_code_snapshot IS DISTINCT FROM e.employee_code
                                  OR d.employee_name_snapshot IS DISTINCT FROM e.employee_name
                                  OR d.company_name_snapshot IS DISTINCT FROM c.company_name
                                  OR d.shift_snapshot IS DISTINCT FROM
                                     CASE WHEN upper(btrim(e.shift)) = 'NIGHT' THEN 'Night' ELSE 'Morning' END)) THEN
                        RAISE EXCEPTION 'Payroll % cannot be approved: its payslip details are missing or out of date', NEW.payroll_id;
                    END IF;
                    RETURN NEW;
                END $body$ LANGUAGE plpgsql;
                $fn$;
                    END IF;
                    IF to_regprocedure('guard_payroll_children()') IS NOT NULL THEN
                        EXECUTE $fn$
                CREATE OR REPLACE FUNCTION guard_payroll_children() RETURNS trigger AS $body$
                DECLARE
                    pids BIGINT[] := ARRAY[]::BIGINT[];
                    pid  BIGINT;
                    st   VARCHAR(50);
                BEGIN
                    IF current_setting('app.allow_cascade_delete', true) = 'on' THEN
                        IF TG_OP = 'DELETE' THEN
                            -- Released pay is kept for good, even when a company or person is being deleted.
                            IF TG_TABLE_NAME = 'payroll_details' THEN
                                SELECT status INTO st FROM payrolls WHERE payroll_id = OLD.payroll_id;
                            ELSE
                                SELECT p.status INTO st
                                FROM payroll_details d JOIN payrolls p ON p.payroll_id = d.payroll_id
                                WHERE d.payroll_detail_id = OLD.payroll_detail_id;
                            END IF;
                            IF st = 'DISTRIBUTED' THEN
                                RAISE EXCEPTION 'Released pay cannot be deleted';
                            END IF;
                            RETURN OLD;
                        END IF;
                        IF TG_OP = 'UPDATE' AND TG_TABLE_NAME = 'payroll_items'
                           AND NEW.payroll_detail_id = OLD.payroll_detail_id
                           AND NEW.item_type_id = OLD.item_type_id
                           AND NEW.amount = OLD.amount
                           AND NEW.schedule_id IS NULL THEN
                            RETURN NEW;
                        END IF;
                    END IF;

                    IF TG_TABLE_NAME = 'payroll_details' THEN
                        IF TG_OP <> 'INSERT' THEN pids := pids || OLD.payroll_id; END IF;
                        IF TG_OP <> 'DELETE' THEN pids := pids || NEW.payroll_id; END IF;
                    ELSE
                        IF TG_OP <> 'INSERT' THEN
                            pids := pids || (SELECT payroll_id FROM payroll_details
                                             WHERE payroll_detail_id = OLD.payroll_detail_id);
                        END IF;
                        IF TG_OP <> 'DELETE' THEN
                            pids := pids || (SELECT payroll_id FROM payroll_details
                                             WHERE payroll_detail_id = NEW.payroll_detail_id);
                        END IF;
                    END IF;

                    FOREACH pid IN ARRAY pids LOOP
                        SELECT status INTO st FROM payrolls WHERE payroll_id = pid;
                        IF st = 'DISTRIBUTED' THEN
                            RAISE EXCEPTION 'Payroll % is distributed and locked', pid;
                        ELSIF st = 'APPROVED' THEN
                            UPDATE payrolls SET status = 'FOR_REVIEW' WHERE payroll_id = pid;
                        END IF;
                    END LOOP;

                    IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
                    RETURN NEW;
                END $body$ LANGUAGE plpgsql;
                $fn$;
                    END IF;
                END $do$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                -- The rules as they were before the payslip details were saved.
                DO $do$
                BEGIN
                    IF to_regprocedure('guard_payroll()') IS NOT NULL THEN
                        EXECUTE $fn$
                CREATE OR REPLACE FUNCTION guard_payroll() RETURNS trigger AS $body$
                BEGIN
                    IF TG_OP = 'DELETE' AND current_setting('app.allow_cascade_delete', true) = 'on' THEN
                        RETURN OLD;
                    END IF;

                    IF TG_OP = 'UPDATE'
                       AND current_setting('app.allow_cascade_delete', true) = 'on'
                       AND NEW.status = OLD.status
                       AND NEW.total_employees = OLD.total_employees
                       AND NEW.total_gross_salary = OLD.total_gross_salary
                       AND NEW.total_deductions = OLD.total_deductions
                       AND NEW.total_net_salary = OLD.total_net_salary
                       AND NEW.total_employer_contribution = OLD.total_employer_contribution
                       AND NEW.approved_at IS NOT DISTINCT FROM OLD.approved_at
                       AND NEW.distributed_at IS NOT DISTINCT FROM OLD.distributed_at THEN
                        RETURN NEW;
                    END IF;

                    IF TG_OP = 'INSERT' THEN
                        IF NEW.status <> 'DRAFT' THEN
                            RAISE EXCEPTION 'A new payroll must start as DRAFT';
                        END IF;
                        RETURN NEW;
                    END IF;

                    IF OLD.status = 'DISTRIBUTED' THEN
                        RAISE EXCEPTION 'Payroll % is distributed and locked', OLD.payroll_id;
                    END IF;
                    IF TG_OP = 'DELETE' THEN
                        RETURN OLD;
                    END IF;

                    IF NEW.status <> OLD.status AND (OLD.status, NEW.status) NOT IN (
                           ('DRAFT','FOR_REVIEW'), ('FOR_REVIEW','APPROVED'),
                           ('APPROVED','FOR_REVIEW'), ('APPROVED','DISTRIBUTED')) THEN
                        RAISE EXCEPTION 'Invalid payroll status change: % -> %', OLD.status, NEW.status;
                    END IF;

                    IF NEW.status IN ('DRAFT','FOR_REVIEW') THEN      -- approval is invalidated (FR-PAY-013)
                        NEW.approved_by := NULL;
                        NEW.approved_at := NULL;
                    END IF;
                    RETURN NEW;
                END $body$ LANGUAGE plpgsql;
                $fn$;
                    END IF;
                    IF to_regprocedure('guard_payroll_children()') IS NOT NULL THEN
                        EXECUTE $fn$
                CREATE OR REPLACE FUNCTION guard_payroll_children() RETURNS trigger AS $body$
                DECLARE
                    pids BIGINT[] := ARRAY[]::BIGINT[];
                    pid  BIGINT;
                    st   VARCHAR(50);
                BEGIN
                    IF current_setting('app.allow_cascade_delete', true) = 'on' THEN
                        IF TG_OP = 'DELETE' THEN
                            RETURN OLD;
                        END IF;
                        IF TG_OP = 'UPDATE' AND TG_TABLE_NAME = 'payroll_items'
                           AND NEW.payroll_detail_id = OLD.payroll_detail_id
                           AND NEW.item_type_id = OLD.item_type_id
                           AND NEW.amount = OLD.amount
                           AND NEW.schedule_id IS NULL THEN
                            RETURN NEW;
                        END IF;
                    END IF;

                    IF TG_TABLE_NAME = 'payroll_details' THEN
                        IF TG_OP <> 'INSERT' THEN pids := pids || OLD.payroll_id; END IF;
                        IF TG_OP <> 'DELETE' THEN pids := pids || NEW.payroll_id; END IF;
                    ELSE
                        IF TG_OP <> 'INSERT' THEN
                            pids := pids || (SELECT payroll_id FROM payroll_details
                                             WHERE payroll_detail_id = OLD.payroll_detail_id);
                        END IF;
                        IF TG_OP <> 'DELETE' THEN
                            pids := pids || (SELECT payroll_id FROM payroll_details
                                             WHERE payroll_detail_id = NEW.payroll_detail_id);
                        END IF;
                    END IF;

                    FOREACH pid IN ARRAY pids LOOP
                        SELECT status INTO st FROM payrolls WHERE payroll_id = pid;
                        IF st = 'DISTRIBUTED' THEN
                            RAISE EXCEPTION 'Payroll % is distributed and locked', pid;
                        ELSIF st = 'APPROVED' THEN
                            UPDATE payrolls SET status = 'FOR_REVIEW' WHERE payroll_id = pid;
                        END IF;
                    END LOOP;

                    IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
                    RETURN NEW;
                END $body$ LANGUAGE plpgsql;
                $fn$;
                    END IF;
                END $do$;
                """);

            migrationBuilder.DropColumn(
                name: "company_name_snapshot",
                table: "payroll_details");

            migrationBuilder.DropColumn(
                name: "employee_code_snapshot",
                table: "payroll_details");

            migrationBuilder.DropColumn(
                name: "employee_name_snapshot",
                table: "payroll_details");

            migrationBuilder.DropColumn(
                name: "shift_snapshot",
                table: "payroll_details");
        }
    }
}
