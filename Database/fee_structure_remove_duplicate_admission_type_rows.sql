-- ============================================================
-- Fee Structure — remove the duplicate New/Old rows (option 1: keep the split
-- "Tuition Fee + Other Fee" set saved under "All / Not Set")
--
-- Problem: for Classes 1-10 the same term fee exists twice —
--   All / Not Set : Tuition Fee X + Other Fee Y   (e.g. 6 Class: 7,600 + 3,500)
--   New and Old   : Tuition Fee X+Y               (e.g. 6 Class: 11,100)
-- Fee collection charges All/Not Set rows to every student IN ADDITION to their
-- New/Old rows, so New/Old students are charged twice.
--
-- This script deletes ONLY New/Old (or any other admission-type) rows that have an
-- All/Not Set row for the same class + category + year + fee type + term/period.
-- Classes with only New/Old rows (LKG, UKG) or only All/Not Set rows (Nursery) are
-- untouched. Receipts are not affected (they don't reference fee_structures rows);
-- outstanding recalculates on the next load.
--
-- Run on the school's tenant DB. Runs in a transaction that ROLLS BACK by default:
-- check the preview and the counts, then change ROLLBACK to COMMIT and run again.
-- ============================================================

SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @AcademicYearId INT = 0;   -- <<< SET THIS: academic_year_id of 2026-2027

SELECT academic_year_id, academic_year, status FROM academic_years ORDER BY academic_year_id DESC;

IF @AcademicYearId = 0
BEGIN
    RAISERROR('Set @AcademicYearId at the top of the script first.', 16, 1);
    RETURN;
END

-- Rows to delete: admission-typed rows that duplicate an unscoped row
IF OBJECT_ID('tempdb..#dup') IS NOT NULL DROP TABLE #dup;
SELECT s.fee_structure_id
INTO   #dup
FROM   fee_structures s
WHERE  s.academic_year_id = @AcademicYearId
  AND  ISNULL(LTRIM(RTRIM(s.admission_type)), '') <> ''
  AND  EXISTS (SELECT 1 FROM fee_structures u
               WHERE  u.class_id         = s.class_id
                 AND  u.fee_category_id  = s.fee_category_id
                 AND  u.academic_year_id = s.academic_year_id
                 AND  u.school_id        = s.school_id
                 AND  u.fee_type_id      = s.fee_type_id
                 AND  ISNULL(u.term_id, 0)       = ISNULL(s.term_id, 0)
                 AND  ISNULL(u.fee_period_id, 0) = ISNULL(s.fee_period_id, 0)
                 AND  ISNULL(LTRIM(RTRIM(u.admission_type)), '') = ''
                 AND  ISNULL(u.status, 'Active') <> 'Inactive');

-- PREVIEW: what will be deleted
SELECT c.class_name, fc.category_name, ft.fee_type_name,
       ISNULL(t.term_name, fp.period_label) AS term_or_period,
       s.admission_type, s.amount, s.fee_structure_id
FROM   #dup d
JOIN   fee_structures s   ON s.fee_structure_id = d.fee_structure_id
JOIN   classes c          ON c.class_id = s.class_id
JOIN   fee_categories fc  ON fc.fee_category_id = s.fee_category_id
JOIN   fee_types ft       ON ft.fee_type_id = s.fee_type_id
LEFT   JOIN terms t       ON t.term_id = s.term_id
LEFT   JOIN fee_periods fp ON fp.fee_period_id = s.fee_period_id
ORDER BY c.class_name, s.admission_type, t.order_no;

SELECT COUNT(*) AS rows_to_delete FROM #dup;   -- expected 60 for Classes 1-10 (10 classes x 2 types x 3 terms)

BEGIN TRANSACTION;

DELETE fs FROM fee_structures fs JOIN #dup d ON d.fee_structure_id = fs.fee_structure_id;
PRINT CONCAT('Deleted: ', @@ROWCOUNT);

-- RESULT: what each class has left for the year
SELECT c.class_name, fc.category_name,
       ISNULL(CAST(NULLIF(LTRIM(RTRIM(fs.admission_type)), '') AS VARCHAR(30)), '(All / Not Set)') AS admission_type,
       COUNT(*) AS fee_rows, SUM(fs.amount) AS total_amount
FROM   fee_structures fs
JOIN   classes c         ON c.class_id = fs.class_id
JOIN   fee_categories fc ON fc.fee_category_id = fs.fee_category_id
WHERE  fs.academic_year_id = @AcademicYearId
  AND  ISNULL(fs.status, 'Active') <> 'Inactive'
GROUP BY c.class_name, fc.category_name, fs.admission_type
ORDER BY c.class_name, 3;

ROLLBACK;   -- <<< change to COMMIT once the preview and result look right
