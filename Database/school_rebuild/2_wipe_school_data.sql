-- ============================================================================
-- SCHOOL REBUILD — STEP 2 of 4: wipe the school's migrated data (+ receipts,
-- gateway orders, concessions) so AscentMigration can load it fresh.
--
-- Run on the school's TENANT DB, AFTER step 1. Set @SchoolId below.
-- TAKE A FULL DATABASE BACKUP FIRST (Plesk → Databases → Export dump).
--
-- Kept untouched: users / roles / permissions, staff, hostels, gateway keys,
-- SMS + R2 config, school-wide announcements / events / calendar, and the
-- _keep_* backup tables from step 1.
--
-- Safety:
--   * Refuses to run unless step 1's backup exists and still matches.
--   * Refuses to run if a table it does not know how to keep has rows
--     (attendance, marks, homework, class subjects, exam master, …).
--   * Everything runs in ONE transaction. @Commit = 0 (default) = dry run:
--     it deletes, prints the counts, then ROLLS BACK. Set @Commit = 1 to apply.
-- ============================================================================
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @SchoolId INT = 0;      -- <<< SET THIS (same as step 1)
DECLARE @Commit   BIT = 0;      -- <<< 0 = dry run, 1 = really delete

IF @SchoolId <= 0 BEGIN RAISERROR('Set @SchoolId first.', 16, 1); RETURN; END

-- ── Guard 1: step 1 backup exists and is complete ───────────────────────────
IF OBJECT_ID('dbo._keep_receipts') IS NULL OR OBJECT_ID('dbo._keep_receipt_items') IS NULL
   OR OBJECT_ID('dbo._keep_gateway_orders') IS NULL OR OBJECT_ID('dbo._keep_concessions') IS NULL
   OR OBJECT_ID('dbo._keep_receipt_date_changes') IS NULL
BEGIN RAISERROR('Step 1 backup tables not found — run 1_backup_webapp_receipts.sql first.', 16, 1); RETURN; END

IF (SELECT COUNT(*) FROM fee_receipts WHERE school_id = @SchoolId AND source = 'webapp')
   <> (SELECT COUNT(*) FROM dbo._keep_receipts WHERE school_id = @SchoolId)
   OR (SELECT COUNT(*) FROM fee_concessions WHERE school_id = @SchoolId)
   <> (SELECT COUNT(*) FROM dbo._keep_concessions WHERE school_id = @SchoolId)
   OR (SELECT COUNT(*) FROM payment_gateway_orders WHERE school_id = @SchoolId)
   <> (SELECT COUNT(*) FROM dbo._keep_gateway_orders WHERE school_id = @SchoolId)
BEGIN
    RAISERROR('New receipts / concessions / orders appeared after step 1 — re-run step 1, then this.', 16, 1);
    RETURN;
END

-- ── Guard 2: nothing we would silently lose ─────────────────────────────────
DECLARE @blockers NVARCHAR(MAX) = N'';
IF EXISTS (SELECT 1 FROM student_attendance       WHERE school_id = @SchoolId) SET @blockers += N' student_attendance';
IF EXISTS (SELECT 1 FROM student_marks            WHERE school_id = @SchoolId) SET @blockers += N' student_marks';
IF EXISTS (SELECT 1 FROM student_mobile_accounts  WHERE school_id = @SchoolId) SET @blockers += N' student_mobile_accounts';
IF EXISTS (SELECT 1 FROM homework                 WHERE school_id = @SchoolId) SET @blockers += N' homework';
IF EXISTS (SELECT 1 FROM class_subjects           WHERE school_id = @SchoolId) SET @blockers += N' class_subjects';
IF EXISTS (SELECT 1 FROM class_teacher_assignments WHERE school_id = @SchoolId) SET @blockers += N' class_teacher_assignments';
IF EXISTS (SELECT 1 FROM exam_master              WHERE school_id = @SchoolId) SET @blockers += N' exam_master';
IF EXISTS (SELECT 1 FROM hostel_fee_structures    WHERE school_id = @SchoolId) SET @blockers += N' hostel_fee_structures';
IF EXISTS (SELECT 1 FROM calendar_events          WHERE school_id = @SchoolId AND academic_year_id IS NOT NULL) SET @blockers += N' calendar_events';
IF EXISTS (SELECT 1 FROM announcements            WHERE school_id = @SchoolId AND class_id IS NOT NULL) SET @blockers += N' announcements(class)';
IF EXISTS (SELECT 1 FROM school_events            WHERE school_id = @SchoolId AND class_id IS NOT NULL) SET @blockers += N' school_events(class)';
IF @blockers <> N''
BEGIN
    RAISERROR(N'Stopped — these tables have data this script would lose:%s. Send the counts from step 1.', 16, 1, @blockers);
    RETURN;
END

-- ── Wipe (children first) ───────────────────────────────────────────────────
BEGIN TRANSACTION;

    DELETE FROM fee_receipt_date_changes WHERE school_id = @SchoolId;  PRINT CONCAT('fee_receipt_date_changes : ', @@ROWCOUNT);
    DELETE FROM payment_gateway_orders   WHERE school_id = @SchoolId;  PRINT CONCAT('payment_gateway_orders   : ', @@ROWCOUNT);
    DELETE FROM fee_receipt_items        WHERE school_id = @SchoolId;  PRINT CONCAT('fee_receipt_items        : ', @@ROWCOUNT);
    DELETE FROM fee_receipts             WHERE school_id = @SchoolId;  PRINT CONCAT('fee_receipts             : ', @@ROWCOUNT);
    DELETE FROM fee_concessions          WHERE school_id = @SchoolId;  PRINT CONCAT('fee_concessions          : ', @@ROWCOUNT);
    DELETE FROM exam_types               WHERE school_id = @SchoolId;  PRINT CONCAT('exam_types               : ', @@ROWCOUNT);
    DELETE FROM grade_types              WHERE school_id = @SchoolId;  PRINT CONCAT('grade_types              : ', @@ROWCOUNT);
    DELETE FROM students                 WHERE school_id = @SchoolId;  PRINT CONCAT('students                 : ', @@ROWCOUNT);
    DELETE FROM subjects                 WHERE school_id = @SchoolId;  PRINT CONCAT('subjects                 : ', @@ROWCOUNT);
    DELETE FROM sections                 WHERE school_id = @SchoolId;  PRINT CONCAT('sections                 : ', @@ROWCOUNT);
    DELETE FROM bus_fee_structures       WHERE school_id = @SchoolId;  PRINT CONCAT('bus_fee_structures       : ', @@ROWCOUNT);
    DELETE FROM fee_structures           WHERE school_id = @SchoolId;  PRINT CONCAT('fee_structures           : ', @@ROWCOUNT);
    DELETE FROM fee_periods              WHERE school_id = @SchoolId;  PRINT CONCAT('fee_periods              : ', @@ROWCOUNT);
    DELETE FROM buses                    WHERE school_id = @SchoolId;  PRINT CONCAT('buses                    : ', @@ROWCOUNT);
    DELETE FROM bus_routes               WHERE school_id = @SchoolId;  PRINT CONCAT('bus_routes               : ', @@ROWCOUNT);
    DELETE FROM terms                    WHERE school_id = @SchoolId;  PRINT CONCAT('terms                    : ', @@ROWCOUNT);
    DELETE FROM fee_types                WHERE school_id = @SchoolId;  PRINT CONCAT('fee_types                : ', @@ROWCOUNT);
    DELETE FROM classes                  WHERE school_id = @SchoolId;  PRINT CONCAT('classes                  : ', @@ROWCOUNT);
    DELETE FROM fee_categories           WHERE school_id = @SchoolId;  PRINT CONCAT('fee_categories           : ', @@ROWCOUNT);
    DELETE FROM class_groups             WHERE school_id = @SchoolId;  PRINT CONCAT('class_groups             : ', @@ROWCOUNT);
    DELETE FROM academic_years           WHERE school_id = @SchoolId;  PRINT CONCAT('academic_years           : ', @@ROWCOUNT);
    DELETE FROM payment_modes            WHERE school_id = @SchoolId;  PRINT CONCAT('payment_modes            : ', @@ROWCOUNT);

    -- AscentMigration creates _migration_log WITHOUT a schema prefix, so it lands in the
    -- migration login's default schema — not always dbo. Clear it in every schema.
    DECLARE @logSql NVARCHAR(MAX) = N'';
    SELECT @logSql += N'DELETE FROM ' + QUOTENAME(s.name) + N'._migration_log; PRINT CONCAT(''' +
                      s.name + N'._migration_log : '', @@ROWCOUNT);'
    FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id
    WHERE t.name = '_migration_log';
    IF @logSql <> N'' EXEC sp_executesql @logSql;

IF @Commit = 1
BEGIN
    COMMIT TRANSACTION;
    PRINT '*** COMMITTED — now run AscentMigration for this school (step 3 of the guide). ***';
END
ELSE
BEGIN
    ROLLBACK TRANSACTION;
    PRINT '*** DRY RUN — rolled back, nothing deleted. Set @Commit = 1 to apply. ***';
END
