-- =====================================================================
-- MCT Payroll System - Migration: v4 -> v5 (Secure user login & sessions)
-- See docs/specs/0002-secure-user-login/index.md
-- Idempotent single-transaction migration for existing v4 databases.
-- =====================================================================

BEGIN;

-- 1. Precheck: abort if any ADMIN or SUPERVISOR lacks a non-blank email or has a duplicate email.
DO $$
DECLARE
    missing_email_count    INTEGER;
    duplicate_email_count  INTEGER;
BEGIN
    SELECT COUNT(*) INTO missing_email_count
    FROM employees
    WHERE role IN ('ADMIN', 'SUPERVISOR')
      AND (employee_email IS NULL OR btrim(employee_email) = '');

    IF missing_email_count > 0 THEN
        RAISE EXCEPTION 'Migration aborted: % ADMIN/SUPERVISOR employee row(s) have a NULL or blank employee_email. Assign a unique email before running this migration.', missing_email_count;
    END IF;

    SELECT COUNT(*) INTO duplicate_email_count
    FROM (
        SELECT LOWER(btrim(employee_email)) AS norm_email
        FROM employees
        WHERE role IN ('ADMIN', 'SUPERVISOR')
          AND employee_email IS NOT NULL
        GROUP BY LOWER(btrim(employee_email))
        HAVING COUNT(*) > 1
    ) dup;

    IF duplicate_email_count > 0 THEN
        RAISE EXCEPTION 'Migration aborted: % duplicate case-insensitive employee_email value(s) found among ADMIN/SUPERVISOR rows. Resolve duplicates before running this migration.', duplicate_email_count;
    END IF;
END $$;

-- 2. Drop legacy username constraint, index, and column on employees.
ALTER TABLE employees
    DROP CONSTRAINT IF EXISTS ck_employees_role_credentials;

DROP INDEX IF EXISTS ux_employees_username;

ALTER TABLE employees
    DROP COLUMN IF EXISTS username;

-- 3. Add persistent account lockout columns to employees.
ALTER TABLE employees
    ADD COLUMN IF NOT EXISTS failed_login_attempts INTEGER NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS locked_until TIMESTAMPTZ;

ALTER TABLE employees
    DROP CONSTRAINT IF EXISTS ck_employees_failed_login_attempts;

ALTER TABLE employees
    ADD CONSTRAINT ck_employees_failed_login_attempts
        CHECK (failed_login_attempts >= 0);

-- 4. Recreate role credential constraint (email + password required for ADMIN/SUPERVISOR).
ALTER TABLE employees
    ADD CONSTRAINT ck_employees_role_credentials CHECK (
        (role = 'EMPLOYEE' AND password_hash IS NULL)
        OR (
            role IN ('ADMIN','SUPERVISOR')
            AND employee_email IS NOT NULL AND btrim(employee_email) <> ''
            AND password_hash IS NOT NULL AND btrim(password_hash) <> ''
        )
    );

-- Ensure partial unique email index exists for login roles.
CREATE UNIQUE INDEX IF NOT EXISTS ux_employees_email
    ON employees (LOWER(employee_email))
    WHERE employee_email IS NOT NULL AND role IN ('ADMIN','SUPERVISOR');

-- 5. Create persisted auth_sessions table.
CREATE TABLE IF NOT EXISTS auth_sessions (
    session_id        BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    employee_id       BIGINT       NOT NULL REFERENCES employees(employee_id) ON DELETE CASCADE,
    token_hash        VARCHAR(64)  NOT NULL,
    machine_name      VARCHAR(100),
    created_at        TIMESTAMPTZ  NOT NULL DEFAULT now(),
    last_activity_at  TIMESTAMPTZ  NOT NULL DEFAULT now(),
    expires_at        TIMESTAMPTZ  NOT NULL,
    revoked_at        TIMESTAMPTZ
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_auth_sessions_token_hash
    ON auth_sessions (token_hash);

CREATE INDEX IF NOT EXISTS ix_auth_sessions_employee_active
    ON auth_sessions (employee_id, revoked_at, expires_at);

-- 6. Create persisted password_reset_tokens table.
CREATE TABLE IF NOT EXISTS password_reset_tokens (
    token_id     BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    employee_id  BIGINT      NOT NULL REFERENCES employees(employee_id) ON DELETE CASCADE,
    token_hash   VARCHAR(64) NOT NULL,
    created_at   TIMESTAMPTZ NOT NULL DEFAULT now(),
    expires_at   TIMESTAMPTZ NOT NULL,
    used_at      TIMESTAMPTZ,
    revoked_at   TIMESTAMPTZ
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_password_reset_tokens_token_hash
    ON password_reset_tokens (token_hash);

CREATE INDEX IF NOT EXISTS ix_password_reset_tokens_employee_expires
    ON password_reset_tokens (employee_id, expires_at);

COMMIT;
