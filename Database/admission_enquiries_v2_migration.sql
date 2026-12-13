-- ============================================================
-- Admission Enquiry form v2 (Phase 160) — redesigned public form
--   + academic_year_label   : the chosen year as text (next year may not exist in academic_years yet)
--   + primary_contact       : Father | Mother | Guardian (who to call)
--   + contact_mobile        : the primary contact's mobile (rate limits, duplicates, spam blocks)
--   + guardian_name/_mobile/_email
--   father_name / father_mobile become optional (the main contact can be the mother or a guardian)
--   present_grade and sibling grade widened to 60 (they now hold the school's class names)
-- Existing rows are backfilled (primary_contact = Father, contact_mobile = father_mobile).
--
-- Idempotent. Run per tenant DB AFTER admission_enquiries_migration.sql and BEFORE
-- deploying the Phase 160 API (it reads and writes these columns).
-- No dbo. prefix — hosted tenant DBs keep tables in the login's default schema.
-- ============================================================

IF OBJECT_ID('admission_enquiries', 'U') IS NULL
BEGIN
    RAISERROR('admission_enquiries does not exist — run admission_enquiries_migration.sql first.', 16, 1);
    RETURN;
END
GO

IF COL_LENGTH('admission_enquiries', 'academic_year_label') IS NULL
    ALTER TABLE admission_enquiries ADD academic_year_label VARCHAR(20) NULL;
IF COL_LENGTH('admission_enquiries', 'primary_contact') IS NULL
    ALTER TABLE admission_enquiries ADD primary_contact VARCHAR(10) NULL;
IF COL_LENGTH('admission_enquiries', 'contact_mobile') IS NULL
    ALTER TABLE admission_enquiries ADD contact_mobile VARCHAR(15) NULL;
IF COL_LENGTH('admission_enquiries', 'guardian_name') IS NULL
    ALTER TABLE admission_enquiries ADD guardian_name VARCHAR(100) NULL;
IF COL_LENGTH('admission_enquiries', 'guardian_mobile') IS NULL
    ALTER TABLE admission_enquiries ADD guardian_mobile VARCHAR(15) NULL;
IF COL_LENGTH('admission_enquiries', 'guardian_email') IS NULL
    ALTER TABLE admission_enquiries ADD guardian_email VARCHAR(100) NULL;
GO

ALTER TABLE admission_enquiries ALTER COLUMN father_name   VARCHAR(100) NULL;
ALTER TABLE admission_enquiries ALTER COLUMN father_mobile VARCHAR(15)  NULL;
ALTER TABLE admission_enquiries ALTER COLUMN present_grade VARCHAR(60)  NULL;
ALTER TABLE admission_enquiry_siblings ALTER COLUMN grade  VARCHAR(60)  NULL;
GO

UPDATE e SET
    primary_contact     = ISNULL(e.primary_contact, 'Father'),
    contact_mobile      = ISNULL(e.contact_mobile, e.father_mobile),
    academic_year_label = ISNULL(e.academic_year_label, ay.academic_year)
FROM admission_enquiries e
LEFT JOIN academic_years ay ON ay.academic_year_id = e.academic_year_id
WHERE e.primary_contact IS NULL OR e.contact_mobile IS NULL OR e.academic_year_label IS NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes
               WHERE name = 'IX_admission_enquiries_contact_created'
                 AND object_id = OBJECT_ID('admission_enquiries'))
    CREATE INDEX IX_admission_enquiries_contact_created ON admission_enquiries (contact_mobile, created_at);
GO

PRINT 'admission_enquiries v2 columns ready.';
