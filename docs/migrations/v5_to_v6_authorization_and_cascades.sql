-- =====================================================================
-- MCT Payroll System - Migration: v5 -> v6 (Role-based authorization & cascades)
-- See docs/specs/0003-role-based-authorization/index.md
-- Idempotent single-transaction migration for existing v5 databases.
-- =====================================================================

BEGIN;

-- Helper procedure-like block: drops any existing FK on (table_name, column_name)
-- and recreates it with the desired ON DELETE action.
CREATE OR REPLACE FUNCTION pg_temp.replace_fk(
    p_table TEXT,
    p_column TEXT,
    p_ref_table TEXT,
    p_ref_column TEXT,
    p_on_delete TEXT
) RETURNS void AS $$
DECLARE
    fk_name TEXT;
    new_fk_name TEXT;
BEGIN
    FOR fk_name IN
        SELECT con.conname
        FROM pg_constraint con
        JOIN pg_class rel ON rel.oid = con.conrelid
        JOIN pg_namespace nsp ON nsp.oid = rel.relnamespace
        JOIN pg_attribute att ON att.attrelid = rel.oid AND att.attnum = ANY(con.conkey)
        WHERE con.contype = 'f'
          AND nsp.nspname = 'public'
          AND rel.relname = p_table
          AND att.attname = p_column
          AND array_length(con.conkey, 1) = 1
    LOOP
        EXECUTE format('ALTER TABLE %I DROP CONSTRAINT %I', p_table, fk_name);
    END LOOP;

    new_fk_name := format('fk_%s_%s', p_table, p_column);
    EXECUTE format(
        'ALTER TABLE %I ADD CONSTRAINT %I FOREIGN KEY (%I) REFERENCES %I(%I) ON DELETE %s',
        p_table, new_fk_name, p_column, p_ref_table, p_ref_column, p_on_delete
    );
END $$ LANGUAGE plpgsql;

-- 1. Make employees.company_id and actor columns nullable.
ALTER TABLE employees ALTER COLUMN company_id DROP NOT NULL;
ALTER TABLE employee_deductions ALTER COLUMN created_by DROP NOT NULL;
ALTER TABLE attendance_files ALTER COLUMN uploaded_by DROP NOT NULL;
ALTER TABLE attendance ALTER COLUMN recorded_by DROP NOT NULL;
ALTER TABLE payrolls ALTER COLUMN created_by DROP NOT NULL;
ALTER TABLE payroll_adjustments ALTER COLUMN created_by DROP NOT NULL;

-- 2. Update foreign key delete behaviors per spec 0003 AC-1.
-- employees
SELECT pg_temp.replace_fk('employees', 'company_id', 'companies', 'company_id', 'SET NULL');

-- employee_companies
SELECT pg_temp.replace_fk('employee_companies', 'employee_id', 'employees', 'employee_id', 'CASCADE');
SELECT pg_temp.replace_fk('employee_companies', 'company_id', 'companies', 'company_id', 'CASCADE');

-- employee_salaries & allowances
SELECT pg_temp.replace_fk('employee_salaries', 'employee_id', 'employees', 'employee_id', 'CASCADE');
SELECT pg_temp.replace_fk('employee_allowances', 'employee_id', 'employees', 'employee_id', 'CASCADE');

-- employee_deductions & schedules
SELECT pg_temp.replace_fk('employee_deductions', 'employee_id', 'employees', 'employee_id', 'CASCADE');
SELECT pg_temp.replace_fk('employee_deductions', 'created_by', 'employees', 'employee_id', 'SET NULL');
SELECT pg_temp.replace_fk('deduction_schedules', 'deduction_id', 'employee_deductions', 'deduction_id', 'CASCADE');

-- attendance
SELECT pg_temp.replace_fk('attendance_files', 'company_id', 'companies', 'company_id', 'CASCADE');
SELECT pg_temp.replace_fk('attendance_files', 'uploaded_by', 'employees', 'employee_id', 'SET NULL');
SELECT pg_temp.replace_fk('attendance_imports', 'attendance_file_id', 'attendance_files', 'attendance_file_id', 'CASCADE');
SELECT pg_temp.replace_fk('attendance_imports', 'matched_employee_id', 'employees', 'employee_id', 'SET NULL');
SELECT pg_temp.replace_fk('attendance', 'employee_id', 'employees', 'employee_id', 'CASCADE');
SELECT pg_temp.replace_fk('attendance', 'company_id', 'companies', 'company_id', 'CASCADE');
SELECT pg_temp.replace_fk('attendance', 'import_id', 'attendance_imports', 'import_id', 'SET NULL');
SELECT pg_temp.replace_fk('attendance', 'recorded_by', 'employees', 'employee_id', 'SET NULL');

-- payrolls, details, items, adjustments
SELECT pg_temp.replace_fk('payrolls', 'company_id', 'companies', 'company_id', 'CASCADE');
SELECT pg_temp.replace_fk('payrolls', 'created_by', 'employees', 'employee_id', 'SET NULL');
SELECT pg_temp.replace_fk('payrolls', 'approved_by', 'employees', 'employee_id', 'SET NULL');
SELECT pg_temp.replace_fk('payrolls', 'distributed_by', 'employees', 'employee_id', 'SET NULL');
SELECT pg_temp.replace_fk('payroll_details', 'payroll_id', 'payrolls', 'payroll_id', 'CASCADE');
SELECT pg_temp.replace_fk('payroll_details', 'employee_id', 'employees', 'employee_id', 'CASCADE');
SELECT pg_temp.replace_fk('payroll_items', 'payroll_detail_id', 'payroll_details', 'payroll_detail_id', 'CASCADE');
SELECT pg_temp.replace_fk('payroll_items', 'schedule_id', 'deduction_schedules', 'schedule_id', 'SET NULL');
SELECT pg_temp.replace_fk('payroll_items', 'adjustment_id', 'payroll_adjustments', 'adjustment_id', 'CASCADE');
SELECT pg_temp.replace_fk('payroll_adjustments', 'employee_id', 'employees', 'employee_id', 'CASCADE');
SELECT pg_temp.replace_fk('payroll_adjustments', 'origin_payroll_detail_id', 'payroll_details', 'payroll_detail_id', 'CASCADE');
SELECT pg_temp.replace_fk('payroll_adjustments', 'applied_payroll_id', 'payrolls', 'payroll_id', 'SET NULL');
SELECT pg_temp.replace_fk('payroll_adjustments', 'created_by', 'employees', 'employee_id', 'SET NULL');

-- auth sessions & reset tokens
SELECT pg_temp.replace_fk('auth_sessions', 'employee_id', 'employees', 'employee_id', 'CASCADE');
SELECT pg_temp.replace_fk('password_reset_tokens', 'employee_id', 'employees', 'employee_id', 'CASCADE');

-- audit_logs preserved forever via ON DELETE SET NULL
SELECT pg_temp.replace_fk('audit_logs', 'employee_id', 'employees', 'employee_id', 'SET NULL');
SELECT pg_temp.replace_fk('audit_logs', 'company_id', 'companies', 'company_id', 'SET NULL');

-- 3. Relax payrolls CHECK constraints so approved_by/distributed_by may become NULL on actor deletion
--    while approved_at/distributed_at remain required.
DO $$
DECLARE
    chk_name TEXT;
BEGIN
    FOR chk_name IN
        SELECT con.conname
        FROM pg_constraint con
        JOIN pg_class rel ON rel.oid = con.conrelid
        JOIN pg_namespace nsp ON nsp.oid = rel.relnamespace
        WHERE con.contype = 'c'
          AND nsp.nspname = 'public'
          AND rel.relname = 'payrolls'
          AND (
              pg_get_constraintdef(con.oid) ILIKE '%approved_by%'
              OR pg_get_constraintdef(con.oid) ILIKE '%distributed_by%'
              OR con.conname IN ('ck_payrolls_approved_at', 'ck_payrolls_distributed_at')
          )
    LOOP
        EXECUTE format('ALTER TABLE payrolls DROP CONSTRAINT %I', chk_name);
    END LOOP;
END $$;

ALTER TABLE payrolls
    ADD CONSTRAINT ck_payrolls_approved_at
        CHECK (status <> 'APPROVED' OR approved_at IS NOT NULL);

ALTER TABLE payrolls
    ADD CONSTRAINT ck_payrolls_distributed_at
        CHECK (status <> 'DISTRIBUTED' OR (approved_at IS NOT NULL AND distributed_at IS NOT NULL));

-- 4. Update audit_logs immutability trigger so FK ON DELETE SET NULL succeeds only during
--    authorized cascade delete transactions while blocking all direct updates/deletes.
CREATE OR REPLACE FUNCTION block_audit_changes() RETURNS trigger AS $$
BEGIN
    IF TG_OP = 'UPDATE'
       AND current_setting('app.allow_cascade_delete', true) = 'on'
       AND NEW.audit_id = OLD.audit_id
       AND NEW.module = OLD.module
       AND NEW.action = OLD.action
       AND NEW.table_name = OLD.table_name
       AND NEW.record_id IS NOT DISTINCT FROM OLD.record_id
       AND NEW.old_values IS NOT DISTINCT FROM OLD.old_values
       AND NEW.new_values IS NOT DISTINCT FROM OLD.new_values
       AND NEW.created_at = OLD.created_at
       AND (NEW.employee_id IS NULL OR NEW.employee_id = OLD.employee_id)
       AND (NEW.company_id IS NULL OR NEW.company_id = OLD.company_id) THEN
        RETURN NEW;
    END IF;

    RAISE EXCEPTION 'audit_logs is append-only';
END $$ LANGUAGE plpgsql;

-- 5. Update payroll lock guard triggers to allow cascade deletes (and FK SET NULL updates)
--    only when SET LOCAL app.allow_cascade_delete = 'on' is set in the transaction.
CREATE OR REPLACE FUNCTION guard_payroll() RETURNS trigger AS $$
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

    IF NEW.status IN ('DRAFT','FOR_REVIEW') THEN
        NEW.approved_by := NULL;
        NEW.approved_at := NULL;
    END IF;
    RETURN NEW;
END $$ LANGUAGE plpgsql;

CREATE OR REPLACE FUNCTION guard_payroll_children() RETURNS trigger AS $$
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
END $$ LANGUAGE plpgsql;

CREATE OR REPLACE FUNCTION guard_deduction_schedule() RETURNS trigger AS $$
BEGIN
    IF TG_OP = 'DELETE' AND current_setting('app.allow_cascade_delete', true) = 'on' THEN
        RETURN OLD;
    END IF;

    IF EXISTS (SELECT 1
               FROM payroll_items i
               JOIN payroll_details d ON d.payroll_detail_id = i.payroll_detail_id
               JOIN payrolls p        ON p.payroll_id        = d.payroll_id
               WHERE i.schedule_id = OLD.schedule_id AND p.status = 'DISTRIBUTED') THEN
        RAISE EXCEPTION 'Schedule % belongs to a distributed payroll', OLD.schedule_id;
    END IF;
    IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
    RETURN NEW;
END $$ LANGUAGE plpgsql;

CREATE OR REPLACE FUNCTION guard_payroll_adjustment() RETURNS trigger AS $$
DECLARE st VARCHAR(50);
BEGIN
    IF current_setting('app.allow_cascade_delete', true) = 'on' THEN
        IF TG_OP = 'DELETE' THEN
            RETURN OLD;
        END IF;
        IF TG_OP = 'UPDATE'
           AND NEW.employee_id = OLD.employee_id
           AND NEW.origin_payroll_detail_id = OLD.origin_payroll_detail_id
           AND NEW.amount = OLD.amount
           AND NEW.status = OLD.status
           AND (NEW.applied_payroll_id IS NULL OR NEW.applied_payroll_id = OLD.applied_payroll_id)
           AND (NEW.created_by IS NULL OR NEW.created_by = OLD.created_by) THEN
            RETURN NEW;
        END IF;
    END IF;

    IF TG_OP <> 'INSERT' THEN
        IF OLD.applied_payroll_id IS NOT NULL THEN
            SELECT status INTO st FROM payrolls WHERE payroll_id = OLD.applied_payroll_id;
            IF st = 'DISTRIBUTED' THEN
                RAISE EXCEPTION 'Adjustment % belongs to a distributed payroll', OLD.adjustment_id;
            END IF;
        END IF;
    END IF;
    IF TG_OP <> 'DELETE' THEN
        IF NEW.applied_payroll_id IS NOT NULL THEN
            SELECT status INTO st FROM payrolls WHERE payroll_id = NEW.applied_payroll_id;
            IF st = 'DISTRIBUTED' THEN
                RAISE EXCEPTION 'Cannot apply an adjustment to a distributed payroll';
            END IF;
        END IF;
    END IF;
    IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
    RETURN NEW;
END $$ LANGUAGE plpgsql;

COMMIT;
