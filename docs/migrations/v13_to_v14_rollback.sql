-- =====================================================================
-- MCT Payroll System - Undo of v13 -> v14, before reinstalling the older app version
-- Puts back the two older payroll rules so the older app can approve payrolls. The four new columns stay; they do no harm.
-- Before upgrading again, reopen and approve again any payroll the older app approved, and check released ones by hand.
-- =====================================================================

BEGIN;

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

COMMIT;
