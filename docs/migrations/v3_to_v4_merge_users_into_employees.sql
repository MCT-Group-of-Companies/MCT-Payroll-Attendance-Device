-- =====================================================================
-- MCT Payroll System - Migration: v3 -> v4 (Merge users into employees)
-- See docs/specs/0001-merge-users-into-employees.md
-- Runs in a single transaction on an existing v3 development database.
-- =====================================================================

BEGIN;

-- 1. Add login and role columns to employees
ALTER TABLE employees
    ADD COLUMN IF NOT EXISTS role VARCHAR(50) NOT NULL DEFAULT 'EMPLOYEE'
        CHECK (role IN ('ADMIN','SUPERVISOR','EMPLOYEE')),
    ADD COLUMN IF NOT EXISTS username VARCHAR(50),
    ADD COLUMN IF NOT EXISTS password_hash VARCHAR(255),
    ADD COLUMN IF NOT EXISTS last_login_at TIMESTAMPTZ;

-- Normalize blank emails on existing employee rows to NULL
UPDATE employees
SET employee_email = NULL
WHERE employee_email IS NOT NULL AND btrim(employee_email) = '';

-- 2. Create employee_companies join table
CREATE TABLE IF NOT EXISTS employee_companies (
    employee_id  BIGINT      NOT NULL REFERENCES employees(employee_id) ON DELETE CASCADE,
    company_id   BIGINT      NOT NULL REFERENCES companies(company_id),
    created_at   TIMESTAMPTZ NOT NULL DEFAULT now(),
    PRIMARY KEY (employee_id, company_id)
);

-- 3. Build temporary user -> employee mapping table and migrate users
CREATE TEMP TABLE tmp_user_employee_map (
    old_user_id      BIGINT PRIMARY KEY,
    new_employee_id  BIGINT NOT NULL
) ON COMMIT DROP;

DO $$
DECLARE
    has_is_admin      BOOLEAN;
    default_company   BIGINT;
    u                 RECORD;
    matched_emp_id    BIGINT;
    match_count       INTEGER;
    target_company    BIGINT;
    derived_role      VARCHAR(50);
    derived_status    VARCHAR(50);
    norm_username     VARCHAR(50);
    norm_email        VARCHAR(100);
    gen_code          VARCHAR(50);
    suffix            INTEGER;
BEGIN
    SELECT EXISTS (
        SELECT 1
        FROM information_schema.columns
        WHERE table_schema = 'public'
          AND table_name = 'users'
          AND column_name = 'is_admin'
    ) INTO has_is_admin;

    -- Ensure a default company exists for any user without an existing employee match
    SELECT company_id INTO default_company
    FROM companies
    WHERE LOWER(company_name) = 'mct'
    LIMIT 1;

    IF default_company IS NULL THEN
        SELECT company_id INTO default_company
        FROM companies
        ORDER BY company_id
        LIMIT 1;
    END IF;

    IF default_company IS NULL THEN
        INSERT INTO companies (company_name, is_active)
        VALUES ('MCT', TRUE)
        RETURNING company_id INTO default_company;
    END IF;

    FOR u IN
        EXECUTE CASE
            WHEN has_is_admin THEN
                'SELECT user_id, username, password_hash, full_name, email, is_active, last_login_at,
                        CASE WHEN is_admin THEN ''ADMIN'' ELSE ''SUPERVISOR'' END AS mapped_role
                 FROM users
                 ORDER BY user_id'
            ELSE
                'SELECT u.user_id, u.username, u.password_hash, u.full_name, u.email, u.is_active, u.last_login_at,
                        CASE WHEN UPPER(COALESCE(r.role_name, '''')) LIKE ''%ADMIN%'' THEN ''ADMIN'' ELSE ''SUPERVISOR'' END AS mapped_role
                 FROM users u
                 LEFT JOIN roles r ON r.role_id = u.role_id
                 ORDER BY u.user_id'
        END
    LOOP
        norm_username := NULLIF(btrim(u.username), '');
        norm_email := NULLIF(btrim(u.email), '');
        derived_role := u.mapped_role;
        derived_status := CASE WHEN u.is_active THEN 'ACTIVE' ELSE 'INACTIVE' END;
        matched_emp_id := NULL;

        IF norm_email IS NOT NULL THEN
            SELECT COUNT(*), MIN(e.employee_id)
            INTO match_count, matched_emp_id
            FROM employees e
            WHERE LOWER(e.employee_email) = LOWER(norm_email)
              AND NOT EXISTS (
                  SELECT 1 FROM tmp_user_employee_map m WHERE m.new_employee_id = e.employee_id
              );

            IF match_count <> 1 THEN
                matched_emp_id := NULL;
            END IF;
        END IF;

        IF matched_emp_id IS NOT NULL THEN
            UPDATE employees
            SET role          = derived_role,
                username      = norm_username,
                password_hash = u.password_hash,
                last_login_at = u.last_login_at,
                status        = CASE WHEN u.is_active THEN status ELSE 'INACTIVE' END
            WHERE employee_id = matched_emp_id;
        ELSE
            SELECT uc.company_id INTO target_company
            FROM user_companies uc
            WHERE uc.user_id = u.user_id
            ORDER BY uc.company_id
            LIMIT 1;

            IF target_company IS NULL THEN
                target_company := default_company;
            END IF;

            gen_code := 'USR-' || u.user_id::TEXT;
            suffix := 1;
            WHILE EXISTS (SELECT 1 FROM employees WHERE employee_code = gen_code) LOOP
                gen_code := 'USR-' || u.user_id::TEXT || '-' || suffix::TEXT;
                suffix := suffix + 1;
            END LOOP;

            INSERT INTO employees (
                company_id, employee_code, employee_name, employee_email,
                status, role, username, password_hash, last_login_at
            )
            VALUES (
                target_company, gen_code, u.full_name, norm_email,
                derived_status, derived_role, norm_username, u.password_hash, u.last_login_at
            )
            RETURNING employee_id INTO matched_emp_id;
        END IF;

        INSERT INTO tmp_user_employee_map (old_user_id, new_employee_id)
        VALUES (u.user_id, matched_emp_id);
    END LOOP;
END $$;

-- 4. Copy user_companies into employee_companies
INSERT INTO employee_companies (employee_id, company_id, created_at)
SELECT m.new_employee_id, uc.company_id, uc.created_at
FROM user_companies uc
JOIN tmp_user_employee_map m ON m.old_user_id = uc.user_id
ON CONFLICT (employee_id, company_id) DO NOTHING;

-- 5. Drop all foreign key constraints that currently reference users(user_id)
DO $$
DECLARE
    fk RECORD;
BEGIN
    FOR fk IN
        SELECT conrelid::regclass AS tbl, conname
        FROM pg_constraint
        WHERE contype = 'f'
          AND confrelid = 'users'::regclass
    LOOP
        EXECUTE format('ALTER TABLE %s DROP CONSTRAINT %I', fk.tbl, fk.conname);
    END LOOP;
END $$;

-- 6. Rewrite actor IDs via the mapping table
UPDATE employee_deductions d
SET created_by = m.new_employee_id
FROM tmp_user_employee_map m
WHERE d.created_by = m.old_user_id;

UPDATE attendance_files f
SET uploaded_by = m.new_employee_id
FROM tmp_user_employee_map m
WHERE f.uploaded_by = m.old_user_id;

UPDATE attendance a
SET recorded_by = m.new_employee_id
FROM tmp_user_employee_map m
WHERE a.recorded_by = m.old_user_id;

UPDATE payrolls p
SET created_by = m.new_employee_id
FROM tmp_user_employee_map m
WHERE p.created_by = m.old_user_id;

UPDATE payrolls p
SET approved_by = m.new_employee_id
FROM tmp_user_employee_map m
WHERE p.approved_by = m.old_user_id;

UPDATE payrolls p
SET distributed_by = m.new_employee_id
FROM tmp_user_employee_map m
WHERE p.distributed_by = m.old_user_id;

UPDATE payroll_adjustments pa
SET created_by = m.new_employee_id
FROM tmp_user_employee_map m
WHERE pa.created_by = m.old_user_id;

-- 7. Rename audit_logs.user_id -> employee_id and remap values inside controlled trigger toggle
ALTER TABLE audit_logs DISABLE TRIGGER trg_audit_logs_immutable;

ALTER TABLE audit_logs RENAME COLUMN user_id TO employee_id;

UPDATE audit_logs al
SET employee_id = m.new_employee_id
FROM tmp_user_employee_map m
WHERE al.employee_id = m.old_user_id;

DROP INDEX IF EXISTS ix_audit_logs_user;
CREATE INDEX IF NOT EXISTS ix_audit_logs_employee ON audit_logs (employee_id, created_at);

ALTER TABLE audit_logs ENABLE TRIGGER trg_audit_logs_immutable;

-- 8. Add new foreign key constraints pointing to employees(employee_id)
ALTER TABLE employee_deductions
    ADD CONSTRAINT employee_deductions_created_by_fkey
    FOREIGN KEY (created_by) REFERENCES employees(employee_id);

ALTER TABLE attendance_files
    ADD CONSTRAINT attendance_files_uploaded_by_fkey
    FOREIGN KEY (uploaded_by) REFERENCES employees(employee_id);

ALTER TABLE attendance
    ADD CONSTRAINT attendance_recorded_by_fkey
    FOREIGN KEY (recorded_by) REFERENCES employees(employee_id);

ALTER TABLE payrolls
    ADD CONSTRAINT payrolls_created_by_fkey
    FOREIGN KEY (created_by) REFERENCES employees(employee_id),
    ADD CONSTRAINT payrolls_approved_by_fkey
    FOREIGN KEY (approved_by) REFERENCES employees(employee_id),
    ADD CONSTRAINT payrolls_distributed_by_fkey
    FOREIGN KEY (distributed_by) REFERENCES employees(employee_id);

ALTER TABLE payroll_adjustments
    ADD CONSTRAINT payroll_adjustments_created_by_fkey
    FOREIGN KEY (created_by) REFERENCES employees(employee_id);

ALTER TABLE audit_logs
    ADD CONSTRAINT audit_logs_employee_id_fkey
    FOREIGN KEY (employee_id) REFERENCES employees(employee_id);

-- 9. Add partial unique indexes and biconditional credential check constraint on employees
CREATE UNIQUE INDEX IF NOT EXISTS ux_employees_username
    ON employees (LOWER(username))
    WHERE username IS NOT NULL;

CREATE UNIQUE INDEX IF NOT EXISTS ux_employees_email
    ON employees (LOWER(employee_email))
    WHERE employee_email IS NOT NULL AND role IN ('ADMIN','SUPERVISOR');

ALTER TABLE employees
    ADD CONSTRAINT ck_employees_role_credentials CHECK (
        (role = 'EMPLOYEE' AND username IS NULL AND password_hash IS NULL)
        OR (
            role IN ('ADMIN','SUPERVISOR')
            AND username IS NOT NULL AND btrim(username) <> ''
            AND password_hash IS NOT NULL AND btrim(password_hash) <> ''
        )
    );

-- 10. Drop superseded tables
DROP TABLE IF EXISTS user_companies;
DROP TABLE IF EXISTS users;
DROP TABLE IF EXISTS role_permissions;
DROP TABLE IF EXISTS permissions;
DROP TABLE IF EXISTS roles;

COMMIT;
