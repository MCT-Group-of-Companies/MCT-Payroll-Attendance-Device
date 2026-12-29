-- =====================================================================
-- MCT Payroll System - Database schema, v4 (PostgreSQL)
-- Conventions: plural snake_case tables, BIGINT identity PKs,
-- timestamptz for all timestamps, numeric(15,2) for money.
-- No ON DELETE CASCADE on payroll data (RESTRICT by default).
-- Merged users into employees (see docs/specs/0001-merge-users-into-employees.md).
-- =====================================================================

-- ---------------------------------------------------------------------
-- 1. COMPANIES, EMPLOYEES & ACCESS (FR-EMP, FR-COMP, FR-USER)
-- ---------------------------------------------------------------------
CREATE TABLE companies (
    company_id    BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    company_name  VARCHAR(50)  NOT NULL UNIQUE,
    is_active     BOOLEAN      NOT NULL DEFAULT TRUE,
    created_at    TIMESTAMPTZ  NOT NULL DEFAULT now(),
    updated_at    TIMESTAMPTZ  NOT NULL DEFAULT now()
);

-- Single person table for all payroll employees and login accounts (ADMIN / SUPERVISOR).
-- Company memberships for all roles live in employee_companies.
-- Transfer history is kept in audit_logs.
CREATE TABLE employees (
    employee_id     BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    employee_code   VARCHAR(50)  NOT NULL,          -- matched against the Excel import; unique case-insensitively
    employee_name   VARCHAR(100) NOT NULL,
    employee_email  VARCHAR(100),
    status          VARCHAR(50)  NOT NULL DEFAULT 'ACTIVE'
                    CHECK (status IN ('ACTIVE','INACTIVE','RESIGNED','TERMINATED')),
    role                  VARCHAR(50)  NOT NULL DEFAULT 'EMPLOYEE'
                          CHECK (role IN ('ADMIN','SUPERVISOR','EMPLOYEE')),
    auth_user_id          UUID,
    failed_login_attempts INTEGER      NOT NULL DEFAULT 0
                          CHECK (failed_login_attempts >= 0),
    locked_until          TIMESTAMPTZ,
    last_login_at         TIMESTAMPTZ,
    must_change_password  BOOLEAN      NOT NULL DEFAULT false,
    temp_password_expires_at TIMESTAMPTZ,
    date_hired            DATE         NOT NULL DEFAULT CURRENT_DATE,
    shift                 VARCHAR(20)  NOT NULL DEFAULT 'MORNING'
                          CHECK (shift IN ('MORNING','NIGHT')),
    working_days          CHAR(7)      NOT NULL DEFAULT '0111110'
                          CHECK (working_days ~ '^[01]{7}$' AND position('1' in working_days) > 0),
    created_at            TIMESTAMPTZ  NOT NULL DEFAULT now(),
    updated_at            TIMESTAMPTZ  NOT NULL DEFAULT now(),
    CONSTRAINT ck_employees_role_credentials CHECK (
        (role = 'EMPLOYEE' AND auth_user_id IS NULL)
        OR (
            role IN ('ADMIN','SUPERVISOR')
            AND employee_email IS NOT NULL AND btrim(employee_email) <> ''
        )
    )
);
CREATE UNIQUE INDEX ux_employees_code_lower
    ON employees (LOWER(btrim(employee_code)));
CREATE UNIQUE INDEX ux_employees_auth_user_id
    ON employees (auth_user_id)
    WHERE auth_user_id IS NOT NULL;
CREATE UNIQUE INDEX ux_employees_email_all
    ON employees (LOWER(employee_email))
    WHERE employee_email IS NOT NULL;

-- Multi-company membership for EMPLOYEE, SUPERVISOR, and ADMIN records.
CREATE TABLE employee_companies (
    employee_id  BIGINT      NOT NULL REFERENCES employees(employee_id) ON DELETE CASCADE,
    company_id   BIGINT      NOT NULL REFERENCES companies(company_id) ON DELETE CASCADE,
    created_at   TIMESTAMPTZ NOT NULL DEFAULT now(),
    PRIMARY KEY (employee_id, company_id)
);

-- Persisted desktop login sessions (hashed 32-byte tokens, 2-hour inactivity expiry).
CREATE TABLE auth_sessions (
    session_id        BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    employee_id       BIGINT       NOT NULL REFERENCES employees(employee_id) ON DELETE CASCADE,
    token_hash        VARCHAR(64)  NOT NULL,
    machine_name      VARCHAR(100),
    created_at        TIMESTAMPTZ  NOT NULL DEFAULT now(),
    last_activity_at  TIMESTAMPTZ  NOT NULL DEFAULT now(),
    expires_at        TIMESTAMPTZ  NOT NULL,
    revoked_at        TIMESTAMPTZ
);
CREATE UNIQUE INDEX ux_auth_sessions_token_hash
    ON auth_sessions (token_hash);
CREATE INDEX ix_auth_sessions_employee_active
    ON auth_sessions (employee_id, revoked_at, expires_at);

-- Persisted password reset tokens (hashed tokens, ready for future reset workflow).
CREATE TABLE password_reset_tokens (
    token_id     BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    employee_id  BIGINT      NOT NULL REFERENCES employees(employee_id) ON DELETE CASCADE,
    token_hash   VARCHAR(64) NOT NULL,
    created_at   TIMESTAMPTZ NOT NULL DEFAULT now(),
    expires_at   TIMESTAMPTZ NOT NULL,
    used_at      TIMESTAMPTZ,
    revoked_at   TIMESTAMPTZ
);
CREATE UNIQUE INDEX ux_password_reset_tokens_token_hash
    ON password_reset_tokens (token_hash);
CREATE INDEX ix_password_reset_tokens_employee_expires
    ON password_reset_tokens (employee_id, expires_at);

-- One current salary record per employee (change history lives in audit_logs).
-- basic_salary = daily rate. Migration v10 removes the MONTHLY type.
CREATE TABLE employee_salaries (
    salary_info_id  BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    employee_id     BIGINT        NOT NULL UNIQUE REFERENCES employees(employee_id) ON DELETE CASCADE,
    salary_type     VARCHAR(50)   NOT NULL DEFAULT 'MONTHLY'
                    CHECK (salary_type IN ('MONTHLY','DAILY')),
    basic_salary    NUMERIC(15,2) NOT NULL CHECK (basic_salary >= 0),
    created_at      TIMESTAMPTZ   NOT NULL DEFAULT now(),
    updated_at      TIMESTAMPTZ   NOT NULL DEFAULT now()
);

-- Old statutory benefits, one row per employee. Migration v11 moves these to employee_deduction_settings (one row per
-- employee, company, and deduction type). The app no longer reads or writes this table; it is kept for a while as a backup.
CREATE TABLE employee_benefits (
    benefit_id         BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    employee_id        BIGINT        NOT NULL UNIQUE REFERENCES employees(employee_id) ON DELETE CASCADE,
    has_sss            BOOLEAN       NOT NULL DEFAULT false,
    sss_amount         NUMERIC(15,2) NOT NULL DEFAULT 0 CHECK (sss_amount >= 0),
    has_philhealth     BOOLEAN       NOT NULL DEFAULT false,
    philhealth_amount  NUMERIC(15,2) NOT NULL DEFAULT 0 CHECK (philhealth_amount >= 0),
    has_pagibig        BOOLEAN       NOT NULL DEFAULT false,
    pagibig_amount     NUMERIC(15,2) NOT NULL DEFAULT 0 CHECK (pagibig_amount >= 0),
    has_cash_bond      BOOLEAN       NOT NULL DEFAULT false,
    cash_bond_amount   NUMERIC(15,2) NOT NULL DEFAULT 0 CHECK (cash_bond_amount >= 0),
    has_others             BOOLEAN       NOT NULL DEFAULT false,
    others_amount          NUMERIC(15,2) NOT NULL DEFAULT 0 CHECK (others_amount >= 0),
    has_withholding_tax    BOOLEAN       NOT NULL DEFAULT false,
    withholding_tax_amount NUMERIC(15,2) NOT NULL DEFAULT 0 CHECK (withholding_tax_amount >= 0),
    created_at             TIMESTAMPTZ   NOT NULL DEFAULT now(),
    updated_at         TIMESTAMPTZ   NOT NULL DEFAULT now()
);

-- ---------------------------------------------------------------------
-- 2. PAYROLL LOOKUPS & CONFIGURATION (FR-CON-001..009)
--    New databases: after this file, also run migrations/v6_to_v7_company_configuration.sql, v7_to_v8_company_rates.sql, v8_to_v9_payroll_runs.sql, v9_to_v10_daily_pay_and_shifts.sql, v10_to_v11_attendance_staging_and_adjustments.sql, v11_to_v12_attendance_import_metrics.sql, and v12_to_v13_employee_deductions.sql.
-- ---------------------------------------------------------------------
CREATE TABLE payroll_periods (
    payroll_period_id  BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    period_name        VARCHAR(50) NOT NULL,                 -- e.g. 'Dec 2026 - 1st Half'
    period_year        SMALLINT    NOT NULL,
    period_month       SMALLINT    NOT NULL CHECK (period_month BETWEEN 1 AND 12),
    cutoff             SMALLINT    NOT NULL CHECK (cutoff IN (1,2)),   -- 1 = 1st-15th, 2 = 16th-end
    start_date         DATE        NOT NULL,
    end_date           DATE        NOT NULL,
    pay_date           DATE        NOT NULL,
    created_at         TIMESTAMPTZ NOT NULL DEFAULT now(),
    UNIQUE (period_year, period_month, cutoff),
    CHECK (end_date >= start_date)
);

-- Every kind of payroll line: allowances, overtime, adjustments, SSS, tax, loans,
-- employer contributions... One lookup instead of separate allowance/deduction types.
CREATE TABLE payroll_item_types (
    item_type_id  BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    item_code     VARCHAR(50)  NOT NULL UNIQUE,
    item_name     VARCHAR(100) NOT NULL,
    category      VARCHAR(50)  NOT NULL
                  CHECK (category IN ('EARNING','DEDUCTION','EMPLOYER_CONTRIBUTION')),
    frequency     VARCHAR(50)  NOT NULL DEFAULT 'EVERY_PERIOD'          -- FR-CON-008
                  CHECK (frequency IN ('EVERY_PERIOD','FIRST_CUTOFF','SECOND_CUTOFF')),
    is_active     BOOLEAN      NOT NULL DEFAULT TRUE,
    created_at    TIMESTAMPTZ  NOT NULL DEFAULT now(),
    updated_at    TIMESTAMPTZ  NOT NULL DEFAULT now()
);

-- SSS / PhilHealth / Pag-IBIG: one table for bracket and percentage rules.
-- FIXED  -> employee_share / employer_share are peso amounts for the salary bracket
-- PERCENT-> employee_share / employer_share are fractions of salary (0.025 = 2.5%)
CREATE TABLE contribution_rates (
    contribution_rate_id  BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    contribution_type     VARCHAR(50)   NOT NULL
                          CHECK (contribution_type IN ('SSS','PHILHEALTH','PAGIBIG')),
    salary_from           NUMERIC(15,2) NOT NULL,
    salary_to             NUMERIC(15,2),                       -- NULL = no upper limit
    rate_type             VARCHAR(50)   NOT NULL CHECK (rate_type IN ('FIXED','PERCENT')),
    employee_share        NUMERIC(15,4) NOT NULL DEFAULT 0,
    employer_share        NUMERIC(15,4) NOT NULL DEFAULT 0,
    effective_from        DATE          NOT NULL,
    effective_to          DATE,
    created_at            TIMESTAMPTZ   NOT NULL DEFAULT now(),
    updated_at            TIMESTAMPTZ   NOT NULL DEFAULT now(),
    CHECK (salary_to IS NULL OR salary_to >= salary_from),
    CHECK (effective_to IS NULL OR effective_to >= effective_from)
);
CREATE INDEX ix_contribution_rates_lookup
    ON contribution_rates (contribution_type, effective_from, salary_from);

CREATE TABLE tax_brackets (
    tax_bracket_id  BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    pay_basis       VARCHAR(50)   NOT NULL
                    CHECK (pay_basis IN ('SEMI_MONTHLY','MONTHLY','ANNUAL')),
    bracket_from    NUMERIC(15,2) NOT NULL,     -- tax = base_tax + rate * (income - bracket_from)
    bracket_to      NUMERIC(15,2),              -- NULL = no upper limit
    base_tax        NUMERIC(15,2) NOT NULL DEFAULT 0,
    rate            NUMERIC(7,4)  NOT NULL,
    effective_from  DATE          NOT NULL,
    effective_to    DATE,
    created_at      TIMESTAMPTZ   NOT NULL DEFAULT now(),
    updated_at      TIMESTAMPTZ   NOT NULL DEFAULT now(),
    CHECK (bracket_to IS NULL OR bracket_to >= bracket_from),
    CHECK (effective_to IS NULL OR effective_to >= effective_from)
);
CREATE INDEX ix_tax_brackets_lookup ON tax_brackets (pay_basis, effective_from, bracket_from);

-- Key/value rules: overtime multipliers, late/undertime rates, working-days factor, ...
CREATE TABLE payroll_settings (
    setting_id      BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    setting_key     VARCHAR(100) NOT NULL,
    setting_value   VARCHAR(100) NOT NULL,
    description     VARCHAR(250),
    effective_from  DATE         NOT NULL,
    effective_to    DATE,
    created_at      TIMESTAMPTZ  NOT NULL DEFAULT now(),
    updated_at      TIMESTAMPTZ  NOT NULL DEFAULT now(),
    UNIQUE (setting_key, effective_from),
    CHECK (effective_to IS NULL OR effective_to >= effective_from)
);

-- ---------------------------------------------------------------------
-- 3. EMPLOYEE ALLOWANCES & DEDUCTIONS (FR-DED-005..015)
-- ---------------------------------------------------------------------
CREATE TABLE employee_allowances (
    allowance_id    BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    employee_id     BIGINT        NOT NULL REFERENCES employees(employee_id) ON DELETE CASCADE,
    item_type_id    BIGINT        NOT NULL REFERENCES payroll_item_types(item_type_id),
    amount          NUMERIC(15,2) NOT NULL CHECK (amount >= 0),
    effective_date  DATE          NOT NULL,
    status          VARCHAR(50)   NOT NULL DEFAULT 'ACTIVE'
                    CHECK (status IN ('ACTIVE','INACTIVE')),
    remarks         VARCHAR(250),
    created_at      TIMESTAMPTZ   NOT NULL DEFAULT now(),
    updated_at      TIMESTAMPTZ   NOT NULL DEFAULT now()
);
CREATE INDEX ix_employee_allowances_employee ON employee_allowances (employee_id, status);

-- Loans, cash advances and other company deductions (item_type_id says which).
-- Migration v11 adds company_id (whose payroll collects it), the cash bond return columns, and the RETURNED status.
CREATE TABLE employee_deductions (
    deduction_id               BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    employee_id                BIGINT        NOT NULL REFERENCES employees(employee_id) ON DELETE CASCADE,
    item_type_id               BIGINT        NOT NULL REFERENCES payroll_item_types(item_type_id),
    total_amount               NUMERIC(15,2) NOT NULL CHECK (total_amount > 0),
    installment_amount         NUMERIC(15,2) NOT NULL CHECK (installment_amount > 0),
    number_of_installments     INTEGER       NOT NULL CHECK (number_of_installments > 0),
    balance                    NUMERIC(15,2) NOT NULL CHECK (balance >= 0),  -- outstanding
    date_issued                DATE          NOT NULL,
    reference_period_id        BIGINT        NOT NULL REFERENCES payroll_periods(payroll_period_id), -- when incurred
    first_deduction_period_id  BIGINT        NOT NULL REFERENCES payroll_periods(payroll_period_id), -- FR-DED-013
    status                     VARCHAR(50)   NOT NULL DEFAULT 'ACTIVE'
                               CHECK (status IN ('ACTIVE','SUSPENDED','PAID','CANCELLED')),
    remarks                    VARCHAR(250),
    created_by                 BIGINT        REFERENCES employees(employee_id) ON DELETE SET NULL,
    created_at                 TIMESTAMPTZ   NOT NULL DEFAULT now(),
    updated_at                 TIMESTAMPTZ   NOT NULL DEFAULT now()
);
CREATE INDEX ix_employee_deductions_employee ON employee_deductions (employee_id, status);

-- One row per installment per period; payroll reads the SCHEDULED rows of a period.
CREATE TABLE deduction_schedules (
    schedule_id        BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    deduction_id       BIGINT        NOT NULL REFERENCES employee_deductions(deduction_id) ON DELETE CASCADE,
    payroll_period_id  BIGINT        NOT NULL REFERENCES payroll_periods(payroll_period_id),
    amount             NUMERIC(15,2) NOT NULL CHECK (amount > 0),
    status             VARCHAR(50)   NOT NULL DEFAULT 'SCHEDULED'
                       CHECK (status IN ('SCHEDULED','DEDUCTED','SKIPPED')),
    created_at         TIMESTAMPTZ   NOT NULL DEFAULT now(),
    updated_at         TIMESTAMPTZ   NOT NULL DEFAULT now(),
    UNIQUE (deduction_id, payroll_period_id)
);
CREATE INDEX ix_deduction_schedules_pending
    ON deduction_schedules (payroll_period_id) WHERE status = 'SCHEDULED';

-- ---------------------------------------------------------------------
-- 4. ATTENDANCE (FR-ATT)
-- ---------------------------------------------------------------------
CREATE TABLE attendance_files (
    attendance_file_id   BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    company_id           BIGINT       NOT NULL REFERENCES companies(company_id) ON DELETE CASCADE,
    payroll_period_id    BIGINT       NOT NULL REFERENCES payroll_periods(payroll_period_id),
    file_name            VARCHAR(250) NOT NULL,
    file_hash            CHAR(64),
    original_size_bytes  BIGINT       NOT NULL DEFAULT 0,
    stored_size_bytes    BIGINT       NOT NULL DEFAULT 0,
    content_type         VARCHAR(120) NOT NULL DEFAULT 'application/octet-stream',
    compression          VARCHAR(20)  NOT NULL DEFAULT 'GZIP'
                         CONSTRAINT ck_attendance_files_compression CHECK (compression IN ('GZIP','NONE')),
    storage_bucket       VARCHAR(100),
    storage_path         VARCHAR(500),
    duplicate_override   BOOLEAN      NOT NULL DEFAULT FALSE,
    extracted_row_count  INTEGER      NOT NULL DEFAULT 0,
    skipped_row_count    INTEGER      NOT NULL DEFAULT 0
                         CONSTRAINT ck_attendance_files_skipped_row_count CHECK (skipped_row_count >= 0),
    committed_row_count  INTEGER      NOT NULL DEFAULT 0,
    status               VARCHAR(50)  NOT NULL DEFAULT 'DRAFT'
                         CONSTRAINT ck_attendance_files_status CHECK (status IN ('DRAFT','COMMITTED','CANCELLED')),
    uploaded_by          BIGINT       REFERENCES employees(employee_id) ON DELETE SET NULL,
    uploaded_at          TIMESTAMPTZ  NOT NULL DEFAULT now(),
    committed_by         BIGINT       REFERENCES employees(employee_id) ON DELETE SET NULL,
    committed_at         TIMESTAMPTZ
);
CREATE INDEX ix_attendance_files_company_hash ON attendance_files (company_id, file_hash);
CREATE INDEX ix_attendance_files_company_period ON attendance_files (company_id, payroll_period_id, uploaded_at DESC);

-- Staging rows: parsed from Excel or CSV, validated, then pruned upon commit or cancel.
CREATE TABLE attendance_imports (
    import_id            BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    attendance_file_id   BIGINT        NOT NULL REFERENCES attendance_files(attendance_file_id) ON DELETE CASCADE,
    row_number           INTEGER       NOT NULL,
    source_sheet         VARCHAR(40),
    employee_code        VARCHAR(50),
    raw_employee_name    VARCHAR(150),
    attendance_date      DATE,
    am_in                TIME,
    am_out               TIME,
    pm_in                TIME,
    pm_out               TIME,
    ot_in                TIME,
    ot_out               TIME,
    remarks              VARCHAR(250),
    days_worked          NUMERIC(3,2),
    late_minutes         INTEGER
                         CONSTRAINT ck_attendance_imports_late_minutes CHECK (late_minutes IS NULL OR late_minutes >= 0),
    overtime_hours       NUMERIC(7,2),
    undertime_hours      NUMERIC(7,2),
    matched_employee_id  BIGINT        REFERENCES employees(employee_id) ON DELETE SET NULL,
    status               VARCHAR(50)   NOT NULL DEFAULT 'VALID'
                         CONSTRAINT ck_attendance_imports_status CHECK (status IN ('VALID','WARNING_CONFLICT','WARNING_INCOMPLETE','WARNING_NAME_MATCH','ERROR','EXCLUDED')),
    error_message        VARCHAR(250),
    is_excluded          BOOLEAN       NOT NULL DEFAULT FALSE,
    conflict_resolution  VARCHAR(25)
                         CONSTRAINT ck_attendance_imports_conflict_resolution CHECK (conflict_resolution IS NULL OR conflict_resolution IN ('OVERWRITE','KEEP','RECONCILE_PROJECTED')),
    updated_by           BIGINT        REFERENCES employees(employee_id) ON DELETE SET NULL,
    updated_at           TIMESTAMPTZ   NOT NULL DEFAULT now()
);
CREATE INDEX ix_attendance_imports_file_row ON attendance_imports (attendance_file_id, row_number);

-- One row per employee per company per date.
CREATE TABLE attendance (
    attendance_id              BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    employee_id                BIGINT        NOT NULL REFERENCES employees(employee_id) ON DELETE CASCADE,
    company_id                 BIGINT        NOT NULL REFERENCES companies(company_id) ON DELETE CASCADE,
    attendance_date            DATE          NOT NULL,
    attendance_status          VARCHAR(50)   NOT NULL
                               CONSTRAINT ck_attendance_status CHECK (attendance_status IN ('PRESENT','ABSENT','HALF_DAY','OVERTIME_ONLY','UNCONFIRMED')),
    is_projected               BOOLEAN       NOT NULL DEFAULT FALSE,
    reconciled_from_projected  BOOLEAN       NOT NULL DEFAULT FALSE,
    days_worked                NUMERIC(3,2)  NOT NULL DEFAULT 0 CHECK (days_worked BETWEEN 0 AND 1),
    overtime_hours             NUMERIC(7,2)  NOT NULL DEFAULT 0 CHECK (overtime_hours >= 0),
    undertime_hours            NUMERIC(7,2)  NOT NULL DEFAULT 0 CHECK (undertime_hours >= 0),
    late_minutes               INTEGER       NOT NULL DEFAULT 0 CHECK (late_minutes >= 0),
    night_minutes              INTEGER       NOT NULL DEFAULT 0 CHECK (night_minutes >= 0),
    scheduled_minutes          INTEGER       NOT NULL DEFAULT 480
                               CONSTRAINT ck_attendance_scheduled_minutes CHECK (scheduled_minutes BETWEEN 60 AND 1440),
    am_in                      TIME,
    am_out                     TIME,
    pm_in                      TIME,
    pm_out                     TIME,
    ot_in                      TIME,
    ot_out                     TIME,
    attendance_file_id         BIGINT        REFERENCES attendance_files(attendance_file_id) ON DELETE SET NULL,
    import_id                  BIGINT        REFERENCES attendance_imports(import_id) ON DELETE SET NULL,
    remarks                    VARCHAR(250),
    recorded_by                BIGINT        REFERENCES employees(employee_id) ON DELETE SET NULL,
    created_at                 TIMESTAMPTZ   NOT NULL DEFAULT now(),
    updated_at                 TIMESTAMPTZ   NOT NULL DEFAULT now()
);
CREATE UNIQUE INDEX ux_attendance_employee_company_date ON attendance (employee_id, company_id, attendance_date);
CREATE INDEX ix_attendance_company_date ON attendance (company_id, attendance_date);

-- ---------------------------------------------------------------------
-- 5. PAYROLL (FR-PAY)
-- Workflow: DRAFT -> FOR_REVIEW -> APPROVED -> DISTRIBUTED (locked)
-- ---------------------------------------------------------------------
CREATE TABLE payrolls (
    payroll_id                  BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    company_id                  BIGINT        NOT NULL REFERENCES companies(company_id) ON DELETE CASCADE,
    payroll_period_id           BIGINT        NOT NULL REFERENCES payroll_periods(payroll_period_id),
    status                      VARCHAR(50)   NOT NULL DEFAULT 'DRAFT'
                                CHECK (status IN ('DRAFT','FOR_REVIEW','APPROVED','DISTRIBUTED')),
    total_employees             INTEGER       NOT NULL DEFAULT 0,
    total_gross_salary          NUMERIC(15,2) NOT NULL DEFAULT 0,
    total_deductions            NUMERIC(15,2) NOT NULL DEFAULT 0,
    total_net_salary            NUMERIC(15,2) NOT NULL DEFAULT 0,
    total_employer_contribution NUMERIC(15,2) NOT NULL DEFAULT 0,
    created_by                  BIGINT        REFERENCES employees(employee_id) ON DELETE SET NULL,
    created_at                  TIMESTAMPTZ   NOT NULL DEFAULT now(),
    submitted_at                TIMESTAMPTZ,
    approved_by                 BIGINT        REFERENCES employees(employee_id) ON DELETE SET NULL,  -- cleared if edited after approval
    approved_at                 TIMESTAMPTZ,
    distributed_by              BIGINT        REFERENCES employees(employee_id) ON DELETE SET NULL,
    distributed_at              TIMESTAMPTZ,
    updated_at                  TIMESTAMPTZ   NOT NULL DEFAULT now(),
    UNIQUE (company_id, payroll_period_id),
    CONSTRAINT ck_payrolls_approved_at CHECK (status <> 'APPROVED' OR approved_at IS NOT NULL),
    CONSTRAINT ck_payrolls_distributed_at CHECK (status <> 'DISTRIBUTED' OR (approved_at IS NOT NULL AND distributed_at IS NOT NULL))
);

CREATE TABLE payroll_details (
    payroll_detail_id  BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    payroll_id         BIGINT        NOT NULL REFERENCES payrolls(payroll_id) ON DELETE CASCADE,
    employee_id        BIGINT        NOT NULL REFERENCES employees(employee_id) ON DELETE CASCADE,
    basic_salary       NUMERIC(15,2) NOT NULL DEFAULT 0,
    total_allowances   NUMERIC(15,2) NOT NULL DEFAULT 0,
    total_overtime     NUMERIC(15,2) NOT NULL DEFAULT 0,
    total_other_earnings NUMERIC(15,2) NOT NULL DEFAULT 0,   -- e.g. positive adjustments
    gross_salary       NUMERIC(15,2) NOT NULL DEFAULT 0,
    total_deductions   NUMERIC(15,2) NOT NULL DEFAULT 0,
    net_salary         NUMERIC(15,2) NOT NULL DEFAULT 0,
    daily_rate         NUMERIC(15,2),
    -- What the payslip prints. Written at approval; guard_payroll checks them against the records then.
    employee_code_snapshot TEXT,
    employee_name_snapshot TEXT,
    company_name_snapshot  TEXT,
    shift_snapshot         TEXT,
    created_at         TIMESTAMPTZ   NOT NULL DEFAULT now(),
    updated_at         TIMESTAMPTZ   NOT NULL DEFAULT now(),
    UNIQUE (payroll_id, employee_id),
    -- totals must always add up (FR-PAY-005, FR-PAY-007)
    CHECK (gross_salary = basic_salary + total_allowances + total_overtime + total_other_earnings),
    CHECK (net_salary   = gross_salary - total_deductions)
);
CREATE INDEX ix_payroll_details_employee ON payroll_details (employee_id);  -- payslip history

-- Corrections found after distribution, applied to the next payroll (FR-ATT-017, FR-PAY-017).
-- amount > 0 increases pay, amount < 0 decreases it.
CREATE TABLE payroll_adjustments (
    adjustment_id             BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    employee_id               BIGINT        NOT NULL REFERENCES employees(employee_id) ON DELETE CASCADE,
    origin_payroll_detail_id  BIGINT        NOT NULL REFERENCES payroll_details(payroll_detail_id) ON DELETE CASCADE,
    adjustment_type           VARCHAR(50)   NOT NULL
                              CHECK (adjustment_type IN ('ATTENDANCE','SALARY','OTHER')),
    amount                    NUMERIC(15,2) NOT NULL CHECK (amount <> 0),
    reason                    VARCHAR(250)  NOT NULL,
    status                    VARCHAR(50)   NOT NULL DEFAULT 'PENDING'
                              CHECK (status IN ('PENDING','APPLIED','CANCELLED')),
    applied_payroll_id        BIGINT        REFERENCES payrolls(payroll_id) ON DELETE SET NULL,
    created_by                BIGINT        REFERENCES employees(employee_id) ON DELETE SET NULL,
    created_at                TIMESTAMPTZ   NOT NULL DEFAULT now(),
    updated_at                TIMESTAMPTZ   NOT NULL DEFAULT now(),
    CHECK (status <> 'APPLIED' OR applied_payroll_id IS NOT NULL)
);
CREATE INDEX ix_payroll_adjustments_pending
    ON payroll_adjustments (employee_id) WHERE status = 'PENDING';

-- 1:1 companion table storing per-day attendance delta breakdown and void metadata for ATTENDANCE adjustments.
CREATE TABLE attendance_adjustment_details (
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
CREATE INDEX ix_attendance_adjustment_details_date
    ON attendance_adjustment_details (attendance_date, adjustment_id);

-- Every line on a payslip except basic salary: earnings, deductions, employer shares.
-- amount is ALWAYS positive. The sign comes from the item type's category:
--   EARNING adds to gross, DEDUCTION subtracts from net, EMPLOYER_CONTRIBUTION is ignored for net.
-- A negative adjustment is therefore booked as an ADJUSTMENT_DED item (see trigger
-- check_adjustment_item, which keeps item type and amount in line with the adjustment).
CREATE TABLE payroll_items (
    payroll_item_id    BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    payroll_detail_id  BIGINT        NOT NULL REFERENCES payroll_details(payroll_detail_id) ON DELETE CASCADE,
    item_type_id       BIGINT        NOT NULL REFERENCES payroll_item_types(item_type_id),
    amount             NUMERIC(15,2) NOT NULL CHECK (amount >= 0),
    schedule_id        BIGINT        REFERENCES deduction_schedules(schedule_id) ON DELETE SET NULL,
    adjustment_id      BIGINT        REFERENCES payroll_adjustments(adjustment_id) ON DELETE CASCADE,
    remarks            VARCHAR(250),
    created_at         TIMESTAMPTZ   NOT NULL DEFAULT now()
);
CREATE INDEX ix_payroll_items_detail ON payroll_items (payroll_detail_id);
-- The same scheduled deduction / adjustment can only be used once (FR-DED-014):
CREATE UNIQUE INDEX ux_payroll_items_schedule   ON payroll_items (schedule_id)   WHERE schedule_id   IS NOT NULL;
CREATE UNIQUE INDEX ux_payroll_items_adjustment ON payroll_items (adjustment_id) WHERE adjustment_id IS NOT NULL;

-- ---------------------------------------------------------------------
-- 6. AUDIT TRAIL (FR-AUD-001..007, FR-CON-009)
-- ---------------------------------------------------------------------
CREATE TABLE audit_logs (
    audit_id     BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    employee_id  BIGINT       REFERENCES employees(employee_id) ON DELETE SET NULL,
    company_id   BIGINT       REFERENCES companies(company_id) ON DELETE SET NULL,
    module       VARCHAR(50)  NOT NULL,        -- e.g. 'PAYROLL','ATTENDANCE','CONFIG'
    action       VARCHAR(50)  NOT NULL,        -- e.g. 'CREATE','UPDATE','APPROVE','DISTRIBUTE'
    table_name   VARCHAR(100) NOT NULL,
    record_id    BIGINT,
    old_values   JSONB,
    new_values   JSONB,
    created_at   TIMESTAMPTZ  NOT NULL DEFAULT now()
);
CREATE INDEX ix_audit_logs_record   ON audit_logs (table_name, record_id);
CREATE INDEX ix_audit_logs_created  ON audit_logs (created_at);
CREATE INDEX ix_audit_logs_employee ON audit_logs (employee_id, created_at);

-- =====================================================================
-- TRIGGERS
-- =====================================================================

-- updated_at maintenance for every table that has the column
CREATE FUNCTION set_updated_at() RETURNS trigger AS $$
BEGIN
    NEW.updated_at := now();
    RETURN NEW;
END $$ LANGUAGE plpgsql;

DO $$
DECLARE t text;
BEGIN
    FOR t IN SELECT table_name FROM information_schema.columns
             WHERE table_schema = 'public' AND column_name = 'updated_at'
    LOOP
        EXECUTE format('CREATE TRIGGER trg_%I_updated_at BEFORE UPDATE ON %I
                        FOR EACH ROW EXECUTE FUNCTION set_updated_at()', t, t);
    END LOOP;
END $$;

-- Audit logs are append-only (FR-AUD-004); allow FK ON DELETE SET NULL only during cascade delete transactions.
CREATE FUNCTION block_audit_changes() RETURNS trigger AS $$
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

CREATE TRIGGER trg_audit_logs_immutable
    BEFORE UPDATE OR DELETE ON audit_logs
    FOR EACH ROW EXECUTE FUNCTION block_audit_changes();

-- ---------------------------------------------------------------------
-- Payroll workflow and locking (FR-PAY-010..014)
--   * a new payroll always starts as DRAFT
--   * status moves only DRAFT -> FOR_REVIEW -> APPROVED -> DISTRIBUTED
--     (APPROVED -> FOR_REVIEW is allowed: editing an approved payroll cancels approval)
--   * approval needs payslip details that match the employee and company records
--   * a DISTRIBUTED payroll, and everything inside it, can never change or be deleted
-- WHO may press the button is an application permission, not a database rule.
-- ---------------------------------------------------------------------
CREATE FUNCTION guard_payroll() RETURNS trigger AS $$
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
END $$ LANGUAGE plpgsql;

-- payroll_details and payroll_items: checks the payroll they are leaving AND the one
-- they are entering, blocks anything touching a DISTRIBUTED payroll, and sends an
-- APPROVED payroll back to FOR_REVIEW when its contents are edited (FR-PAY-013).
CREATE FUNCTION guard_payroll_children() RETURNS trigger AS $$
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
END $$ LANGUAGE plpgsql;

-- Deduction schedules already deducted in a distributed payroll are frozen.
-- (Mark schedules DEDUCTED before the payroll is flipped to DISTRIBUTED.)
CREATE FUNCTION guard_deduction_schedule() RETURNS trigger AS $$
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

-- Adjustments applied to a distributed payroll are frozen, and nothing new can be
-- attached to a distributed payroll. (Set APPLIED before flipping to DISTRIBUTED.)
CREATE FUNCTION guard_payroll_adjustment() RETURNS trigger AS $$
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

-- An item linked to an adjustment must use the right type (increase -> ADJUSTMENT_ADD,
-- decrease -> ADJUSTMENT_DED), carry the absolute amount, and belong to the same employee.
-- Adjustment item types cannot be used without an adjustment.
CREATE FUNCTION check_adjustment_item() RETURNS trigger AS $$
DECLARE
    code     VARCHAR(50);
    adj_amt  NUMERIC(15,2);
    adj_emp  BIGINT;
    det_emp  BIGINT;
BEGIN
    SELECT item_code INTO code FROM payroll_item_types WHERE item_type_id = NEW.item_type_id;

    IF NEW.adjustment_id IS NULL THEN
        IF code IN ('ADJUSTMENT_ADD','ADJUSTMENT_DED') THEN
            RAISE EXCEPTION 'Item type % requires an adjustment_id', code;
        END IF;
        RETURN NEW;
    END IF;

    SELECT amount, employee_id INTO adj_amt, adj_emp
    FROM payroll_adjustments WHERE adjustment_id = NEW.adjustment_id;
    SELECT employee_id INTO det_emp
    FROM payroll_details WHERE payroll_detail_id = NEW.payroll_detail_id;

    IF adj_emp <> det_emp THEN
        RAISE EXCEPTION 'Adjustment % belongs to a different employee', NEW.adjustment_id;
    END IF;
    IF (adj_amt > 0 AND code <> 'ADJUSTMENT_ADD') OR (adj_amt < 0 AND code <> 'ADJUSTMENT_DED') THEN
        RAISE EXCEPTION 'Adjustment % (%) cannot be booked as %', NEW.adjustment_id, adj_amt, code;
    END IF;
    IF NEW.amount <> ABS(adj_amt) THEN
        RAISE EXCEPTION 'Item amount % must equal the adjustment amount %', NEW.amount, ABS(adj_amt);
    END IF;
    RETURN NEW;
END $$ LANGUAGE plpgsql;

CREATE TRIGGER trg_payrolls_guard
    BEFORE INSERT OR UPDATE OR DELETE ON payrolls
    FOR EACH ROW EXECUTE FUNCTION guard_payroll();
CREATE TRIGGER trg_payroll_details_guard
    BEFORE INSERT OR UPDATE OR DELETE ON payroll_details
    FOR EACH ROW EXECUTE FUNCTION guard_payroll_children();
CREATE TRIGGER trg_payroll_items_guard
    BEFORE INSERT OR UPDATE OR DELETE ON payroll_items
    FOR EACH ROW EXECUTE FUNCTION guard_payroll_children();
CREATE TRIGGER trg_payroll_items_adjustment
    BEFORE INSERT OR UPDATE ON payroll_items
    FOR EACH ROW EXECUTE FUNCTION check_adjustment_item();
CREATE TRIGGER trg_deduction_schedules_guard
    BEFORE UPDATE OR DELETE ON deduction_schedules
    FOR EACH ROW EXECUTE FUNCTION guard_deduction_schedule();
CREATE TRIGGER trg_payroll_adjustments_guard
    BEFORE INSERT OR UPDATE OR DELETE ON payroll_adjustments
    FOR EACH ROW EXECUTE FUNCTION guard_payroll_adjustment();

-- =====================================================================
-- SEED: payroll item types (frequencies are defaults; configurable)
-- =====================================================================
INSERT INTO payroll_item_types (item_code, item_name, category) VALUES
    ('OVERTIME_PAY',     'Overtime Pay',                 'EARNING'),
    ('ADJUSTMENT_ADD',   'Adjustment (Increase)',        'EARNING'),
    ('SSS_EE',           'SSS (Employee)',               'DEDUCTION'),
    ('PHILHEALTH_EE',    'PhilHealth (Employee)',        'DEDUCTION'),
    ('PAGIBIG_EE',       'Pag-IBIG (Employee)',          'DEDUCTION'),
    ('WITHHOLDING_TAX',  'Withholding Tax',              'DEDUCTION'),
    ('LOAN',             'Employee Loan',                'DEDUCTION'),
    ('CASH_ADVANCE',     'Cash Advance',                 'DEDUCTION'),
    ('OTHER_DEDUCTION',  'Other Company Deduction',      'DEDUCTION'),
    ('ADJUSTMENT_DED',   'Adjustment (Decrease)',        'DEDUCTION'),
    ('SSS_ER',           'SSS (Employer)',               'EMPLOYER_CONTRIBUTION'),
    ('PHILHEALTH_ER',    'PhilHealth (Employer)',        'EMPLOYER_CONTRIBUTION'),
    ('PAGIBIG_ER',       'Pag-IBIG (Employer)',          'EMPLOYER_CONTRIBUTION');
