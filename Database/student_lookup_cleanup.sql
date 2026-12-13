-- ============================================================
-- Phase 165 — tidy existing students.nationality / religion / caste_code
-- Run per TENANT DB (ascent_group_{N}), covers every school in the DB.
--
-- Rewrites a value to the standard spelling ONLY when it is clearly the same thing,
-- ignoring case, spaces, hyphens, dots, underscores and slashes:
--   'INDIAN', 'indian ' → India      'bc a', 'BCA', 'B.C-A' → BC-A      'HINDU ', 'Hindhu' → Hindu
-- Anything that doesn't match is LEFT AS IT IS — the student form still shows it as an
-- extra option for that student, and the school can add it in Master Data → Student Lookups.
--
-- students is a temporal table: every changed row is kept in students_history.
--
-- STEP 1: run the PREVIEW (read-only). Check the "becomes" column.
-- STEP 2: run the APPLY block. It ends in ROLLBACK — change it to COMMIT once the
--         affected-row counts match the preview.
-- ============================================================

SET NOCOUNT ON;

IF OBJECT_ID('tempdb..#map') IS NOT NULL DROP TABLE #map;
-- COLLATE DATABASE_DEFAULT: a temp table otherwise takes tempdb's collation, which can
-- clash with the tenant DB's in the joins below.
CREATE TABLE #map (field     VARCHAR(20) COLLATE DATABASE_DEFAULT,
                   match_key VARCHAR(40) COLLATE DATABASE_DEFAULT,
                   canonical VARCHAR(20) COLLATE DATABASE_DEFAULT);

-- match_key = the value upper-cased with spaces - . _ / removed
INSERT INTO #map (field, match_key, canonical) VALUES
 ('nationality','INDIA','India'), ('nationality','INDIAN','India'), ('nationality','IND','India'),
 ('nationality','OTHERS','Others'), ('nationality','OTHER','Others'),

 ('caste_code','OC','OC'),  ('caste_code','BCA','BC-A'), ('caste_code','BCB','BC-B'),
 ('caste_code','BCC','BC-C'), ('caste_code','BCD','BC-D'), ('caste_code','BCE','BC-E'),
 ('caste_code','SC','SC'),  ('caste_code','ST','ST'),

 ('religion','HINDU','Hindu'), ('religion','HINDHU','Hindu'), ('religion','HINDUISM','Hindu'), ('religion','HINDUS','Hindu'),
 ('religion','MUSLIM','Muslim'), ('religion','MUSLIMS','Muslim'), ('religion','ISLAM','Muslim'), ('religion','MUSLEM','Muslim'),
 ('religion','CHRISTIAN','Christian'), ('religion','CHRISTIANS','Christian'), ('religion','CHRISTIANITY','Christian'),
 ('religion','CHRISTAIN','Christian'), ('religion','CHRISTIN','Christian'), ('religion','CHRISTAN','Christian'),
 ('religion','JAIN','Jain'), ('religion','JAINISM','Jain'), ('religion','JAINA','Jain'),
 ('religion','BUDDHIST','Buddhist'), ('religion','BUDHIST','Buddhist'), ('religion','BUDDHISM','Buddhist'), ('religion','BUDDIST','Buddhist'),
 ('religion','SIKH','Sikh'), ('religion','SIKHISM','Sikh'), ('religion','SIKHS','Sikh');
-- Note: BC-D is mapped (spelling only) even though it isn't in the default list — a school
-- that uses it can add BC-D in Master Data → Student Lookups.

-- ── PREVIEW (read-only) ─────────────────────────────────────
;WITH v AS (
    SELECT 'nationality' field, nationality val FROM students WHERE nationality IS NOT NULL
    UNION ALL SELECT 'caste_code', caste_code FROM students WHERE caste_code IS NOT NULL
    UNION ALL SELECT 'religion',   religion   FROM students WHERE religion   IS NOT NULL
)
SELECT v.field,
       '[' + v.val + ']'                       AS current_value,
       COUNT(*)                                AS students,
       ISNULL(m.canonical, '(unchanged)')      AS becomes,
       CASE WHEN m.canonical IS NULL THEN 'no match — left as is'
            WHEN m.canonical = v.val COLLATE Latin1_General_CS_AS
                 AND DATALENGTH(m.canonical) = DATALENGTH(v.val) THEN 'already standard'
            ELSE 'will change' END             AS action
FROM v
LEFT JOIN #map m
  ON m.field = v.field
 AND m.match_key = UPPER(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(LTRIM(RTRIM(v.val)),' ',''),'-',''),'.',''),'_',''),'/',''))
GROUP BY v.field, v.val, m.canonical
ORDER BY v.field, action, students DESC;

-- ── APPLY ───────────────────────────────────────────────────
SET XACT_ABORT ON;
BEGIN TRANSACTION;

UPDATE s SET nationality = m.canonical
FROM students s
JOIN #map m ON m.field = 'nationality'
           AND m.match_key = UPPER(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(LTRIM(RTRIM(s.nationality)),' ',''),'-',''),'.',''),'_',''),'/',''))
WHERE s.nationality <> m.canonical COLLATE Latin1_General_CS_AS
   OR DATALENGTH(s.nationality) <> DATALENGTH(m.canonical);   -- '=' ignores trailing spaces
PRINT 'nationality rows changed: ' + CAST(@@ROWCOUNT AS VARCHAR(10));

UPDATE s SET caste_code = m.canonical
FROM students s
JOIN #map m ON m.field = 'caste_code'
           AND m.match_key = UPPER(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(LTRIM(RTRIM(s.caste_code)),' ',''),'-',''),'.',''),'_',''),'/',''))
WHERE s.caste_code <> m.canonical COLLATE Latin1_General_CS_AS
   OR DATALENGTH(s.caste_code) <> DATALENGTH(m.canonical);   -- '=' ignores trailing spaces
PRINT 'caste_code rows changed: ' + CAST(@@ROWCOUNT AS VARCHAR(10));

UPDATE s SET religion = m.canonical
FROM students s
JOIN #map m ON m.field = 'religion'
           AND m.match_key = UPPER(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(LTRIM(RTRIM(s.religion)),' ',''),'-',''),'.',''),'_',''),'/',''))
WHERE s.religion <> m.canonical COLLATE Latin1_General_CS_AS
   OR DATALENGTH(s.religion) <> DATALENGTH(m.canonical);   -- '=' ignores trailing spaces
PRINT 'religion rows changed: ' + CAST(@@ROWCOUNT AS VARCHAR(10));

ROLLBACK TRANSACTION;   -- ← change to COMMIT TRANSACTION once the counts look right
PRINT 'Done (rolled back unless you switched to COMMIT).';

DROP TABLE #map;
