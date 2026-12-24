-- =====================================================================
-- MCT Payroll System - Migration: v7 -> v8 (Per-company government rates)
--   * company_id NULL = starting rates, used by a company until it saves its own
--   * company_id set  = rates that apply to that company only
-- Idempotent single-transaction migration for existing v7 databases. No existing row is changed.
-- =====================================================================

BEGIN;

ALTER TABLE contribution_rates ADD COLUMN IF NOT EXISTS company_id BIGINT REFERENCES companies(company_id) ON DELETE CASCADE;
ALTER TABLE tax_brackets       ADD COLUMN IF NOT EXISTS company_id BIGINT REFERENCES companies(company_id) ON DELETE CASCADE;

CREATE INDEX IF NOT EXISTS ix_contribution_rates_company ON contribution_rates (company_id);
CREATE INDEX IF NOT EXISTS ix_tax_brackets_company       ON tax_brackets (company_id);

COMMIT;
