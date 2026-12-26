-- =====================================================================
-- MCT Payroll System - Migration: v10 -> v11 (Attendance staging, storage,
-- overtime punches, daily rate snapshot, and post-distribution adjustments)
-- Idempotent single-transaction migration for existing v10 databases.
-- =====================================================================

BEGIN;

-- 1. Drop unnamed legacy CHECK constraints on attendance_files, attendance_imports, and attendance
--    so status migrations and updated constraints never fail with 23514.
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

-- 2. Extend attendance_files for lean staging batches and adaptive GZip storage retention.
ALTER TABLE attendance_files ADD COLUMN IF NOT EXISTS file_hash CHAR(64);
ALTER TABLE attendance_files ADD COLUMN IF NOT EXISTS original_size_bytes BIGINT NOT NULL DEFAULT 0;
ALTER TABLE attendance_files ADD COLUMN IF NOT EXISTS stored_size_bytes BIGINT NOT NULL DEFAULT 0;
ALTER TABLE attendance_files ADD COLUMN IF NOT EXISTS content_type VARCHAR(120) NOT NULL DEFAULT 'application/octet-stream';
ALTER TABLE attendance_files ADD COLUMN IF NOT EXISTS compression VARCHAR(20) NOT NULL DEFAULT 'GZIP';
ALTER TABLE attendance_files ADD COLUMN IF NOT EXISTS storage_bucket VARCHAR(100);
ALTER TABLE attendance_files ADD COLUMN IF NOT EXISTS storage_path VARCHAR(500);
ALTER TABLE attendance_files ADD COLUMN IF NOT EXISTS duplicate_override BOOLEAN NOT NULL DEFAULT FALSE;
ALTER TABLE attendance_files ADD COLUMN IF NOT EXISTS extracted_row_count INTEGER NOT NULL DEFAULT 0;
ALTER TABLE attendance_files ADD COLUMN IF NOT EXISTS committed_row_count INTEGER NOT NULL DEFAULT 0;
ALTER TABLE attendance_files ADD COLUMN IF NOT EXISTS committed_by BIGINT REFERENCES employees(employee_id) ON DELETE SET NULL;
ALTER TABLE attendance_files ADD COLUMN IF NOT EXISTS committed_at TIMESTAMPTZ;

UPDATE attendance_files SET status = 'COMMITTED' WHERE status = 'UPLOADED';

ALTER TABLE attendance_files ALTER COLUMN status SET DEFAULT 'DRAFT';
ALTER TABLE attendance_files DROP CONSTRAINT IF EXISTS ck_attendance_files_status;
ALTER TABLE attendance_files ADD CONSTRAINT ck_attendance_files_status
    CHECK (status IN ('DRAFT', 'COMMITTED', 'CANCELLED'));
ALTER TABLE attendance_files DROP CONSTRAINT IF EXISTS ck_attendance_files_compression;
ALTER TABLE attendance_files ADD CONSTRAINT ck_attendance_files_compression
    CHECK (compression IN ('GZIP', 'NONE'));

CREATE INDEX IF NOT EXISTS ix_attendance_files_company_hash
    ON attendance_files (company_id, file_hash);
DROP INDEX IF EXISTS ix_attendance_files_company_period;
CREATE INDEX ix_attendance_files_company_period
    ON attendance_files (company_id, payroll_period_id, uploaded_at DESC);

-- 3. Extend attendance_imports for interactive staging and cleaning (rows pruned on commit or cancel).
ALTER TABLE attendance_imports ADD COLUMN IF NOT EXISTS source_sheet VARCHAR(40);
ALTER TABLE attendance_imports ADD COLUMN IF NOT EXISTS raw_employee_name VARCHAR(150);
ALTER TABLE attendance_imports ADD COLUMN IF NOT EXISTS am_in TIME;
ALTER TABLE attendance_imports ADD COLUMN IF NOT EXISTS am_out TIME;
ALTER TABLE attendance_imports ADD COLUMN IF NOT EXISTS pm_in TIME;
ALTER TABLE attendance_imports ADD COLUMN IF NOT EXISTS pm_out TIME;
ALTER TABLE attendance_imports ADD COLUMN IF NOT EXISTS ot_in TIME;
ALTER TABLE attendance_imports ADD COLUMN IF NOT EXISTS ot_out TIME;
ALTER TABLE attendance_imports ADD COLUMN IF NOT EXISTS remarks VARCHAR(250);
ALTER TABLE attendance_imports ADD COLUMN IF NOT EXISTS is_excluded BOOLEAN NOT NULL DEFAULT FALSE;
ALTER TABLE attendance_imports ADD COLUMN IF NOT EXISTS conflict_resolution VARCHAR(25);
ALTER TABLE attendance_imports ADD COLUMN IF NOT EXISTS updated_by BIGINT REFERENCES employees(employee_id) ON DELETE SET NULL;
ALTER TABLE attendance_imports ADD COLUMN IF NOT EXISTS updated_at TIMESTAMPTZ NOT NULL DEFAULT now();

UPDATE attendance_imports SET status = 'VALID' WHERE status IN ('PENDING', 'COMMITTED');

ALTER TABLE attendance_imports ALTER COLUMN status SET DEFAULT 'VALID';
ALTER TABLE attendance_imports DROP CONSTRAINT IF EXISTS ck_attendance_imports_status;
ALTER TABLE attendance_imports ADD CONSTRAINT ck_attendance_imports_status
    CHECK (status IN ('VALID', 'WARNING_CONFLICT', 'WARNING_INCOMPLETE', 'WARNING_NAME_MATCH', 'ERROR', 'EXCLUDED'));
ALTER TABLE attendance_imports DROP CONSTRAINT IF EXISTS ck_attendance_imports_conflict_resolution;
ALTER TABLE attendance_imports ADD CONSTRAINT ck_attendance_imports_conflict_resolution
    CHECK (conflict_resolution IS NULL OR conflict_resolution IN ('OVERWRITE', 'KEEP', 'RECONCILE_PROJECTED'));

CREATE INDEX IF NOT EXISTS ix_attendance_imports_file_row
    ON attendance_imports (attendance_file_id, row_number);

-- 4. Extend attendance with OT punches, source file link, projected reconciliation flag,
--    and multi-company unique index (employee_id, company_id, attendance_date).
ALTER TABLE attendance ADD COLUMN IF NOT EXISTS ot_in TIME;
ALTER TABLE attendance ADD COLUMN IF NOT EXISTS ot_out TIME;
ALTER TABLE attendance ADD COLUMN IF NOT EXISTS attendance_file_id BIGINT REFERENCES attendance_files(attendance_file_id) ON DELETE SET NULL;
ALTER TABLE attendance ADD COLUMN IF NOT EXISTS reconciled_from_projected BOOLEAN NOT NULL DEFAULT FALSE;

ALTER TABLE attendance DROP CONSTRAINT IF EXISTS ck_attendance_status;
ALTER TABLE attendance ADD CONSTRAINT ck_attendance_status
    CHECK (attendance_status IN ('PRESENT', 'ABSENT', 'HALF_DAY', 'OVERTIME_ONLY', 'UNCONFIRMED'));

DO $$
DECLARE old_idx RECORD;
BEGIN
    FOR old_idx IN
        SELECT c.conname
        FROM pg_constraint c
        WHERE c.conrelid = 'attendance'::regclass
          AND c.contype = 'u'
          AND pg_get_constraintdef(c.oid) = 'UNIQUE (employee_id, attendance_date)'
    LOOP
        EXECUTE format('ALTER TABLE attendance DROP CONSTRAINT %I', old_idx.conname);
    END LOOP;
END $$;
DROP INDEX IF EXISTS "IX_attendance_employee_id_attendance_date";

CREATE UNIQUE INDEX IF NOT EXISTS ux_attendance_employee_company_date
    ON attendance (employee_id, company_id, attendance_date);
CREATE INDEX IF NOT EXISTS ix_attendance_company_date
    ON attendance (company_id, attendance_date);

-- 5. Preserve daily_rate snapshot on payroll_details for post-distribution pay delta accuracy.
ALTER TABLE payroll_details ADD COLUMN IF NOT EXISTS daily_rate NUMERIC(15,2);

-- 6. Create 1:1 companion table attendance_adjustment_details linked to payroll_adjustments.
CREATE TABLE IF NOT EXISTS attendance_adjustment_details (
    adjustment_id             BIGINT        PRIMARY KEY REFERENCES payroll_adjustments(adjustment_id) ON DELETE CASCADE,
    source_attendance_id      BIGINT        REFERENCES attendance(attendance_id) ON DELETE SET NULL,
    attendance_date           DATE          NOT NULL,
    original_days_worked      NUMERIC(3,2)  NOT NULL,
    corrected_days_worked     NUMERIC(3,2)  NOT NULL,
    original_overtime_hours   NUMERIC(7,2)  NOT NULL,
    corrected_overtime_hours  NUMERIC(7,2)  NOT NULL,
    original_undertime_hours  NUMERIC(7,2)  NOT NULL,
    corrected_undertime_hours NUMERIC(7,2)  NOT NULL,
    original_late_minutes     INTEGER       NOT NULL,
    corrected_late_minutes    INTEGER       NOT NULL,
    original_night_minutes    INTEGER       NOT NULL,
    corrected_night_minutes   INTEGER       NOT NULL,
    voided_by                 BIGINT        REFERENCES employees(employee_id) ON DELETE SET NULL,
    voided_at                 TIMESTAMPTZ,
    void_reason               VARCHAR(250)
);

CREATE INDEX IF NOT EXISTS ix_attendance_adjustment_details_date
    ON attendance_adjustment_details (attendance_date, adjustment_id);

-- Enable RLS with no public API policies; access goes through the application role.
ALTER TABLE attendance_adjustment_details ENABLE ROW LEVEL SECURITY;

COMMIT;
