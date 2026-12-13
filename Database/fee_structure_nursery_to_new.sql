-- ============================================================
-- Fee Structure — move Nursery's "All / Not Set" fee rows to admission type 'New'
-- (one academic year), so the school's fee structure is New/Old only.
--
-- Optional: also sets join_type = 'New' for that year's Nursery students whose join
-- type is blank/other — fee collection applies a 'New' row only to students whose
-- join_type is 'New', so without it they would show no fees.
--
-- Run on the school's tenant DB. Rolls back by default: review the previews, then
-- change ROLLBACK to COMMIT and run again.
-- ============================================================

SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @AcademicYearId INT = 0;               -- <<< SET: academic_year_id of 2026-2027
DECLARE @ClassName      VARCHAR(100) = 'Nursery';
DECLARE @SetStudentsNew BIT = 1;               -- 1 = also set Nursery students' join_type to 'New'

SELECT academic_year_id, academic_year, status, school_id FROM academic_years ORDER BY academic_year_id DESC;

IF @AcademicYearId = 0
BEGIN
    RAISERROR('Set @AcademicYearId at the top of the script first.', 16, 1);
    RETURN;
END

-- PREVIEW 1: the "All / Not Set" rows that become 'New'
SELECT fs.fee_structure_id, c.class_name, fc.category_name, ft.fee_type_name,
       ISNULL(t.term_name, fp.period_label) AS term_or_period, fs.amount
FROM   fee_structures fs
JOIN   classes c          ON c.class_id = fs.class_id
LEFT   JOIN fee_categories fc ON fc.fee_category_id = fs.fee_category_id
LEFT   JOIN fee_types ft  ON ft.fee_type_id = fs.fee_type_id
LEFT   JOIN terms t       ON t.term_id = fs.term_id
LEFT   JOIN fee_periods fp ON fp.fee_period_id = fs.fee_period_id
WHERE  fs.academic_year_id = @AcademicYearId
  AND  LTRIM(RTRIM(c.class_name)) = @ClassName
  AND  ISNULL(LTRIM(RTRIM(fs.admission_type)), '') = '';

-- PREVIEW 2: Nursery students whose join type is not 'New'
SELECT s.student_id, s.admission_no, s.student_name, s.join_type, s.status
FROM   students s
JOIN   classes c ON c.class_id = s.class_id
WHERE  s.academic_year_id = @AcademicYearId
  AND  LTRIM(RTRIM(c.class_name)) = @ClassName
  AND  ISNULL(LTRIM(RTRIM(s.join_type)), '') <> 'New';

-- PREVIEW 3: any OTHER class still holding "All / Not Set" rows this year
-- (those would be hidden in the Fee Structure page once this school has none left — check it's empty)
SELECT c.class_name, COUNT(*) AS all_not_set_rows
FROM   fee_structures fs
JOIN   classes c ON c.class_id = fs.class_id
WHERE  fs.academic_year_id = @AcademicYearId
  AND  LTRIM(RTRIM(c.class_name)) <> @ClassName
  AND  ISNULL(LTRIM(RTRIM(fs.admission_type)), '') = ''
  AND  ISNULL(fs.status, 'Active') <> 'Inactive'
GROUP BY c.class_name;

BEGIN TRANSACTION;

UPDATE fs SET admission_type = 'New'
FROM   fee_structures fs
JOIN   classes c ON c.class_id = fs.class_id
WHERE  fs.academic_year_id = @AcademicYearId
  AND  LTRIM(RTRIM(c.class_name)) = @ClassName
  AND  ISNULL(LTRIM(RTRIM(fs.admission_type)), '') = '';
PRINT CONCAT('Fee rows set to New: ', @@ROWCOUNT);

IF @SetStudentsNew = 1
BEGIN
    UPDATE s SET join_type = 'New'
    FROM   students s
    JOIN   classes c ON c.class_id = s.class_id
    WHERE  s.academic_year_id = @AcademicYearId
      AND  LTRIM(RTRIM(c.class_name)) = @ClassName
      AND  ISNULL(LTRIM(RTRIM(s.join_type)), '') <> 'New';
    PRINT CONCAT('Students set to join_type New: ', @@ROWCOUNT);
END

-- RESULT: admission-type slices for the year
SELECT c.class_name,
       ISNULL(CAST(NULLIF(LTRIM(RTRIM(fs.admission_type)), '') AS VARCHAR(30)), '(All / Not Set)') AS admission_type,
       COUNT(*) AS fee_rows, SUM(fs.amount) AS total_amount
FROM   fee_structures fs
JOIN   classes c ON c.class_id = fs.class_id
WHERE  fs.academic_year_id = @AcademicYearId
  AND  ISNULL(fs.status, 'Active') <> 'Inactive'
GROUP BY c.class_name, fs.admission_type
ORDER BY c.class_name, 2;

ROLLBACK;   -- <<< change to COMMIT once the previews and result look right
