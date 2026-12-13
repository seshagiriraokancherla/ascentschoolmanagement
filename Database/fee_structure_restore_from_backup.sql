-- ============================================================
-- Fee Structure — put back the New/Old (legacy) rows from a backup copy of
-- fee_structures, and remove the "All / Not Set" rows of the classes restored.
--
-- Use after fee_structure_remove_duplicate_admission_type_rows.sql deleted the
-- New/Old rows, when the school's real setup is the legacy New/Old one.
--
-- Restores: backup rows for the year that have an admission type (New/Old/…) and
-- whose fee_structure_id no longer exists in fee_structures — i.e. exactly the rows
-- that were deleted. Nothing references fee_structures rows (receipts store fee
-- type + term, not the structure id), so new ids are fine.
--
-- Run on the school's tenant DB. Rolls back by default: review the previews, then
-- change ROLLBACK to COMMIT and run again.
-- ============================================================

SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @BackupTable    NVARCHAR(300) = N'';  -- <<< SET: backup table, e.g. N'fee_structures_bak_20261123'
                                               --     (or N'OtherDb..fee_structures_bak' if it is in another DB on this server)
DECLARE @AcademicYearId INT = 0;              -- <<< SET: academic_year_id of 2026-2027

SELECT academic_year_id, academic_year, status, school_id FROM academic_years ORDER BY academic_year_id DESC;

IF @BackupTable = N'' OR OBJECT_ID(@BackupTable) IS NULL OR @AcademicYearId = 0
BEGIN
    RAISERROR('Set @BackupTable (must exist) and @AcademicYearId first.', 16, 1);
    RETURN;
END

-- 1. Backup rows that were deleted (typed, this year, id no longer present)
IF OBJECT_ID('tempdb..#bak') IS NOT NULL DROP TABLE #bak;
CREATE TABLE #bak (
    fee_structure_id INT, fee_category_id INT, class_id INT, fee_type_id INT, fee_type_name VARCHAR(100),
    term_id INT, fee_period_id INT, payment_type VARCHAR(10), amount DECIMAL(12,2), description VARCHAR(50),
    status VARCHAR(10), academic_year_id INT, payment_mode_id INT, admission_type VARCHAR(5),
    school_id INT, created_by VARCHAR(25), created_at DATETIME);

DECLARE @sql NVARCHAR(MAX) = N'
INSERT INTO #bak
SELECT b.fee_structure_id, b.fee_category_id, b.class_id, b.fee_type_id, b.fee_type_name,
       b.term_id, b.fee_period_id, b.payment_type, b.amount, b.description,
       b.status, b.academic_year_id, b.payment_mode_id, b.admission_type,
       b.school_id, b.created_by, b.created_at
FROM   ' + @BackupTable + N' b
WHERE  b.academic_year_id = @AcademicYearId
  AND  ISNULL(LTRIM(RTRIM(b.admission_type)), '''') <> ''''
  AND  ISNULL(b.status, ''Active'') <> ''Inactive''
  AND  NOT EXISTS (SELECT 1 FROM fee_structures fs WHERE fs.fee_structure_id = b.fee_structure_id)';
EXEC sp_executesql @sql, N'@AcademicYearId INT', @AcademicYearId = @AcademicYearId;

-- Skip any that were since re-entered (same key + admission type already present)
DELETE b FROM #bak b
WHERE EXISTS (SELECT 1 FROM fee_structures fs
              WHERE fs.school_id = b.school_id AND fs.academic_year_id = b.academic_year_id
                AND fs.class_id = b.class_id AND fs.fee_category_id = b.fee_category_id
                AND fs.fee_type_id = b.fee_type_id
                AND ISNULL(fs.term_id, 0) = ISNULL(b.term_id, 0)
                AND ISNULL(fs.fee_period_id, 0) = ISNULL(b.fee_period_id, 0)
                AND ISNULL(LTRIM(RTRIM(fs.admission_type)), '') = LTRIM(RTRIM(b.admission_type))
                AND ISNULL(fs.status, 'Active') <> 'Inactive');

-- PREVIEW A: rows that will be put back (expected 60: Classes 1-10 x New/Old x 3 terms)
SELECT c.class_name, fc.category_name, ft.fee_type_name, ISNULL(t.term_name, fp.period_label) AS term_or_period,
       b.admission_type, b.amount, b.fee_structure_id AS old_id
FROM   #bak b
LEFT   JOIN classes c          ON c.class_id = b.class_id
LEFT   JOIN fee_categories fc  ON fc.fee_category_id = b.fee_category_id
LEFT   JOIN fee_types ft       ON ft.fee_type_id = b.fee_type_id
LEFT   JOIN terms t            ON t.term_id = b.term_id
LEFT   JOIN fee_periods fp     ON fp.fee_period_id = b.fee_period_id
ORDER BY c.class_name, b.admission_type, t.order_no;

-- 2. "All / Not Set" rows to remove: same year + school + class + category as a restored row
IF OBJECT_ID('tempdb..#del') IS NOT NULL DROP TABLE #del;
SELECT fs.fee_structure_id
INTO   #del
FROM   fee_structures fs
WHERE  fs.academic_year_id = @AcademicYearId
  AND  ISNULL(LTRIM(RTRIM(fs.admission_type)), '') = ''
  AND  EXISTS (SELECT 1 FROM #bak b
               WHERE b.school_id = fs.school_id AND b.class_id = fs.class_id
                 AND b.fee_category_id = fs.fee_category_id);

-- PREVIEW B: "All / Not Set" rows that will be deleted (Tuition + Other Fee of Classes 1-10)
SELECT c.class_name, fc.category_name, ft.fee_type_name, ISNULL(t.term_name, fp.period_label) AS term_or_period,
       fs.amount, fs.fee_structure_id
FROM   #del d
JOIN   fee_structures fs  ON fs.fee_structure_id = d.fee_structure_id
JOIN   classes c          ON c.class_id = fs.class_id
JOIN   fee_categories fc  ON fc.fee_category_id = fs.fee_category_id
JOIN   fee_types ft       ON ft.fee_type_id = fs.fee_type_id
LEFT   JOIN terms t       ON t.term_id = fs.term_id
LEFT   JOIN fee_periods fp ON fp.fee_period_id = fs.fee_period_id
ORDER BY c.class_name, ft.fee_type_name, t.order_no;

-- PREVIEW C: students in those classes whose join type is neither New nor Old.
-- After this script they match NO fee rows (fee collection applies only rows whose admission
-- type is blank or equals the student's join_type). Fix their join type before committing.
SELECT c.class_name, s.admission_no, s.student_name, s.join_type
FROM   students s
JOIN   classes c ON c.class_id = s.class_id
WHERE  s.academic_year_id = @AcademicYearId
  AND  s.status IN ('Active', 'Y')
  AND  ISNULL(LTRIM(RTRIM(s.join_type)), '') NOT IN ('New', 'Old')
  AND  EXISTS (SELECT 1 FROM #bak b WHERE b.school_id = s.school_id AND b.class_id = s.class_id)
ORDER BY c.class_name, s.admission_no;

SELECT (SELECT COUNT(*) FROM #bak) AS rows_to_restore,
       (SELECT COUNT(*) FROM #del) AS all_not_set_rows_to_delete;

BEGIN TRANSACTION;

INSERT INTO fee_structures
    (fee_category_id, class_id, fee_type_id, fee_type_name, term_id, fee_period_id,
     payment_type, amount, description, status, academic_year_id, payment_mode_id,
     admission_type, school_id, created_by, created_at)
SELECT fee_category_id, class_id, fee_type_id, fee_type_name, term_id, fee_period_id,
       payment_type, amount, description, status, academic_year_id, payment_mode_id,
       admission_type, school_id, created_by, created_at
FROM   #bak;
PRINT CONCAT('Restored: ', @@ROWCOUNT);

DELETE fs FROM fee_structures fs JOIN #del d ON d.fee_structure_id = fs.fee_structure_id;
PRINT CONCAT('Deleted "All / Not Set": ', @@ROWCOUNT);

-- RESULT: what each class has for the year now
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

ROLLBACK;   -- <<< change to COMMIT once the previews and result look right
