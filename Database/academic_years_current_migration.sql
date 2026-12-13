-- ============================================================
-- Academic year "Current" flag (Option A — next-year admissions & fees)
--
--   academic_years.is_current  BIT NOT NULL DEFAULT 0
--     1 = the school's operating year (attendance, homework, marks, dashboard, SMS,
--         push, the parent app's non-fee screens). One per school (filtered unique index).
--     status = 'Active' now only means "open for admissions and fee collection",
--     so the running year and next year can both be Active at the same time.
--
-- Backfill: each school's latest Active year is marked current — exactly what the
-- app treated as current before, so nothing changes on the day this runs.
--
-- LOAD-BEARING: run on EVERY tenant DB BEFORE deploying the Option A API
-- (every current-year query orders by is_current).
-- Idempotent — safe to re-run (the backfill only touches schools with no current year).
-- No dbo. prefix — hosted tenant DBs keep tables in the login's default schema.
-- ============================================================

IF COL_LENGTH('academic_years', 'is_current') IS NULL
BEGIN
    ALTER TABLE academic_years
        ADD is_current BIT NOT NULL
            CONSTRAINT DF_academic_years_is_current DEFAULT 0;
    PRINT 'academic_years.is_current added.';
END
ELSE
    PRINT 'academic_years.is_current already exists — skipped.';
GO

-- Backfill: schools that have no current year yet → their latest Active year.
UPDATE ay
SET    is_current = 1
FROM   academic_years ay
WHERE  ay.academic_year_id = (
           SELECT TOP 1 a2.academic_year_id
           FROM   academic_years a2
           WHERE  a2.school_id = ay.school_id AND a2.status = 'Active'
           ORDER BY a2.academic_year_id DESC)
  AND  NOT EXISTS (SELECT 1 FROM academic_years a3
                   WHERE a3.school_id = ay.school_id AND a3.is_current = 1);
PRINT CAST(@@ROWCOUNT AS VARCHAR(10)) + ' school(s) given a current year.';
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes
               WHERE name = 'UQ_academic_years_current'
                 AND object_id = OBJECT_ID('academic_years'))
BEGIN
    CREATE UNIQUE INDEX UQ_academic_years_current
        ON academic_years(school_id) WHERE is_current = 1;
    PRINT 'UQ_academic_years_current created.';
END
ELSE
    PRINT 'UQ_academic_years_current already exists — skipped.';
GO

-- Check: one row per school, showing its current year.
SELECT school_id, academic_year_id, academic_year, status
FROM   academic_years
WHERE  is_current = 1
ORDER BY school_id;
