-- =====================================================================
-- MCT Payroll System - Migration: v11 -> v12 (Attendance company-scoped
-- import skipped row count and staged late minutes)
-- Idempotent single-transaction migration for existing v11 databases.
-- =====================================================================

BEGIN;

-- 1. Track skipped non-active-company rows per uploaded attendance file.
ALTER TABLE attendance_files ADD COLUMN IF NOT EXISTS skipped_row_count INTEGER NOT NULL DEFAULT 0;
ALTER TABLE attendance_files DROP CONSTRAINT IF EXISTS ck_attendance_files_skipped_row_count;
ALTER TABLE attendance_files ADD CONSTRAINT ck_attendance_files_skipped_row_count
    CHECK (skipped_row_count >= 0);

-- 2. Persist raw computed late minutes on staged attendance rows.
ALTER TABLE attendance_imports ADD COLUMN IF NOT EXISTS late_minutes INTEGER;
ALTER TABLE attendance_imports DROP CONSTRAINT IF EXISTS ck_attendance_imports_late_minutes;
ALTER TABLE attendance_imports ADD CONSTRAINT ck_attendance_imports_late_minutes
    CHECK (late_minutes IS NULL OR late_minutes >= 0);

COMMIT;
