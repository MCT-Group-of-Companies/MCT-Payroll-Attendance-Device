-- =====================================================================
-- MCT Payroll System - Migration: v14 -> v15 (Company contributions)
--   * a company can have contributions besides SSS, PhilHealth, and Pag-IBIG, with their own rates
--   * the shared starting rates still allow only those three
-- Only two checks are widened, so no saved data changes. Safe to run twice. The EF Core migration CompanyContributions
-- makes the same changes, so run one or the other. Run v13_to_v14_payslip_snapshots.sql first.
-- =====================================================================

BEGIN;

ALTER TABLE contribution_rates DROP CONSTRAINT IF EXISTS contribution_rates_contribution_type_check;
ALTER TABLE contribution_rates ADD CONSTRAINT contribution_rates_contribution_type_check
    CHECK (company_id IS NOT NULL OR contribution_type IN ('SSS','PHILHEALTH','PAGIBIG'));

ALTER TABLE payroll_item_rules DROP CONSTRAINT IF EXISTS payroll_item_rules_calc_method_check;
ALTER TABLE payroll_item_rules ADD CONSTRAINT payroll_item_rules_calc_method_check
    CHECK (calc_method IN ('FIXED','PERCENT_BASIC','RATE_TABLE'));

COMMIT;
