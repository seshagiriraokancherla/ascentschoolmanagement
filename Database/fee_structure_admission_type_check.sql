-- ============================================================
-- Fee Structure — admission-type slice check (read-only)
--
-- Before the 2026-11-23 fix, saving Fee Structure with Admission Type = "All / Not Set"
-- replaced only the rows with NO admission type, while the grid had shown the New/Old
-- (or legacy-coded) rows too. Saving could therefore ADD a second, unscoped copy of fees
-- that already existed for New/Old. Fee collection charges unscoped rows to EVERY student
-- in addition to their admission-type rows, so such a fee would now be charged twice.
--
-- Run on the school's tenant DB. Nothing here changes data.
-- ============================================================

DECLARE @AcademicYearId INT = 0;   -- <<< set (0 = all years)
DECLARE @ClassId        INT = 0;   -- <<< set the class you saved (0 = all classes)

-- 1. Which admission-type slices exist per class / category
SELECT c.class_name, fc.category_name, ay.academic_year,
       ISNULL(CAST(NULLIF(LTRIM(RTRIM(fs.admission_type)), '') AS VARCHAR(30)), '(All / Not Set)') AS admission_type,
       COUNT(*) AS fee_rows, SUM(fs.amount) AS total_amount
FROM   fee_structures fs
JOIN   classes c          ON c.class_id = fs.class_id
JOIN   fee_categories fc  ON fc.fee_category_id = fs.fee_category_id
JOIN   academic_years ay  ON ay.academic_year_id = fs.academic_year_id
WHERE  ISNULL(fs.status, 'Active') <> 'Inactive'
  AND  (@AcademicYearId = 0 OR fs.academic_year_id = @AcademicYearId)
  AND  (@ClassId = 0 OR fs.class_id = @ClassId)
GROUP BY c.class_name, fc.category_name, ay.academic_year, fs.admission_type
ORDER BY ay.academic_year, c.class_name, fc.category_name, 4;

-- 2. Fees defined BOTH unscoped AND for an admission type on the same term/period
--    (these students would be charged twice)
SELECT c.class_name, fc.category_name, ay.academic_year, ft.fee_type_name,
       ISNULL(t.term_name, fp.period_label) AS term_or_period,
       u.amount  AS all_not_set_amount,
       s.admission_type, s.amount AS admission_type_amount,
       u.fee_structure_id AS unscoped_row_id
FROM   fee_structures u
JOIN   fee_structures s
       ON  s.class_id = u.class_id AND s.fee_category_id = u.fee_category_id
       AND s.academic_year_id = u.academic_year_id AND s.school_id = u.school_id
       AND s.fee_type_id = u.fee_type_id
       AND ISNULL(s.term_id, 0) = ISNULL(u.term_id, 0)
       AND ISNULL(s.fee_period_id, 0) = ISNULL(u.fee_period_id, 0)
       AND ISNULL(LTRIM(RTRIM(s.admission_type)), '') <> ''
       AND ISNULL(s.status, 'Active') <> 'Inactive'
JOIN   classes c          ON c.class_id = u.class_id
JOIN   fee_categories fc  ON fc.fee_category_id = u.fee_category_id
JOIN   academic_years ay  ON ay.academic_year_id = u.academic_year_id
JOIN   fee_types ft       ON ft.fee_type_id = u.fee_type_id
LEFT   JOIN terms t       ON t.term_id = u.term_id
LEFT   JOIN fee_periods fp ON fp.fee_period_id = u.fee_period_id
WHERE  ISNULL(LTRIM(RTRIM(u.admission_type)), '') = ''
  AND  ISNULL(u.status, 'Active') <> 'Inactive'
  AND  (@AcademicYearId = 0 OR u.academic_year_id = @AcademicYearId)
  AND  (@ClassId = 0 OR u.class_id = @ClassId)
ORDER BY ay.academic_year, c.class_name, ft.fee_type_name, 5;

-- If query 2 returns rows you did not intend: in the app, load that class with
-- Admission Type = "All / Not Set", set those amounts to 0 and Save (that removes the
-- unscoped copies), then edit the amounts under New / Old instead.
