-- =====================================================================
-- MCT Payroll System - Migration: v6 -> v7 (Delegate authentication to Supabase Auth)
-- Removes local password_hash storage & password_reset_tokens table.
-- Links login-capable employees (ADMIN / SUPERVISOR) to auth.users(id).
-- Idempotent single-transaction migration.
-- =====================================================================

BEGIN;

-- 1. Drop legacy credential check constraint that required employees.password_hash.
ALTER TABLE employees
    DROP CONSTRAINT IF EXISTS ck_employees_role_credentials;

-- 2. Add auth_user_id UUID column to link employees to Supabase Auth (auth.users.id).
ALTER TABLE employees
    ADD COLUMN IF NOT EXISTS auth_user_id UUID NULL;

-- 3. Drop legacy password_hash column from employees.
ALTER TABLE employees
    DROP COLUMN IF EXISTS password_hash;

-- 4. Unique partial index on auth_user_id (multiple EMPLOYEE rows have NULL).
CREATE UNIQUE INDEX IF NOT EXISTS ux_employees_auth_user_id
    ON employees (auth_user_id)
    WHERE auth_user_id IS NOT NULL;

-- 5. Add FK to auth.users(id) when running on Supabase PostgreSQL.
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

-- 6. Recreate role credential constraint without password_hash.
ALTER TABLE employees
    ADD CONSTRAINT ck_employees_role_credentials
    CHECK (
        (role = 'EMPLOYEE' AND auth_user_id IS NULL)
        OR (role IN ('ADMIN', 'SUPERVISOR') AND employee_email IS NOT NULL AND btrim(employee_email) <> '')
    );

-- 7. Drop legacy local password_reset_tokens table (handled by Supabase Auth).
DROP TABLE IF EXISTS password_reset_tokens;

COMMIT;
