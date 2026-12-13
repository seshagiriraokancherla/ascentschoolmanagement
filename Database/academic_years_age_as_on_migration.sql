-- ============================================================
-- Phase 167 — academic_years.age_as_on
-- The date a child's age is counted on for that academic year (Admission Enquiries
-- list / PDF / CSV "Age" column). Usually 2 June of the year's start year:
-- 2027-2028 → 2027-06-02. Editable per year in Master Data → Academic Years.
--
-- Run once per TENANT DB (ascent_group_{N}). Idempotent.
-- ⚠ LOAD-BEARING: run on every tenant DB BEFORE deploying the Phase 167 API — the API
--   reads this column in the academic-year list that every year dropdown uses.
-- ============================================================

IF COL_LENGTH('academic_years', 'age_as_on') IS NULL
BEGIN
    ALTER TABLE academic_years ADD age_as_on DATE NULL;
    PRINT 'academic_years.age_as_on added.';
END
ELSE
    PRINT 'academic_years.age_as_on already exists — skipped.';
GO

-- Backfill: 2 June of the first 4-digit year (19xx / 20xx) in the label, only where empty.
-- Labels with no such year (e.g. "B-Pharm batch") stay NULL — set those in the UI if needed.
UPDATE academic_years
SET    age_as_on = DATEFROMPARTS(CAST(SUBSTRING(academic_year, PATINDEX('%[12][09][0-9][0-9]%', academic_year), 4) AS INT), 6, 2)
WHERE  age_as_on IS NULL
  AND  PATINDEX('%[12][09][0-9][0-9]%', academic_year) > 0;
PRINT 'age_as_on backfilled: ' + CAST(@@ROWCOUNT AS VARCHAR(10)) + ' year(s).';
GO

-- Check: SELECT academic_year_id, academic_year, age_as_on, school_id FROM academic_years ORDER BY school_id, academic_year_id;
