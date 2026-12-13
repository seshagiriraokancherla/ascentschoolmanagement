-- ============================================================================
-- SCHOOL REBUILD — STEP 4 of 4: remove this school's parent ↔ child links so
-- parents are re-linked to the NEW student ids on their next OTP login.
--
-- Run on ascent_master (NOT the tenant DB), after step 3.
-- No cross-database query — works where each DB has its own SQL login.
--
-- Why: ascent_master.parent_children stores the tenant students.student_id.
-- The fresh migration gave every student a new student_id, so the old links
-- point at students that no longer exist.
--
-- What it does (one transaction):
--   1. Deletes every parent_children row of this school (db_name + school_id).
--   2. Revokes the refresh tokens of those parents, so the parent portal can't
--      silently restore an old session; they must log in again with OTP.
--      verify-otp then finds their children by father_mobile in the tenant DB
--      and creates fresh links with the new student ids (Phase 17 auto-link).
--
-- Not touched: parent_accounts (mobile + device binding stay), links to other
-- schools. A parent who also has children in another school is logged out
-- there too (one extra OTP) — refresh tokens are per parent, not per school.
--
-- Before running: the student's father_mobile in the new data must be the
-- parent's number, otherwise OTP is refused ("not registered").
--
-- @Commit = 0 (default) = preview (deletes, prints counts, rolls back).
-- ============================================================================
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @DbName   VARCHAR(100) = '';   -- <<< SET THIS: tenant DB name, e.g. 'ascent_group_7'
DECLARE @SchoolId INT          = 0;    -- <<< SET THIS (same as steps 1-3)
DECLARE @Commit   BIT          = 0;    -- <<< 0 = preview, 1 = apply

IF @DbName = '' OR @SchoolId <= 0 BEGIN RAISERROR('Set @DbName and @SchoolId first.', 16, 1); RETURN; END

-- Parents of this school
IF OBJECT_ID('tempdb..#parents') IS NOT NULL DROP TABLE #parents;
SELECT DISTINCT parent_id INTO #parents
FROM   dbo.parent_children
WHERE  db_name = @DbName AND school_id = @SchoolId;

PRINT '=== Links that will be removed ===';
SELECT pc.link_id, pc.parent_id, pa.mobile, pc.admission_no, pc.student_name, pc.class_name, pc.student_id
FROM   dbo.parent_children pc
JOIN   dbo.parent_accounts pa ON pa.parent_id = pc.parent_id
WHERE  pc.db_name = @DbName AND pc.school_id = @SchoolId
ORDER  BY pa.mobile, pc.student_name;

PRINT '=== Of these parents, ones also linked to ANOTHER school (they get logged out there too) ===';
SELECT DISTINCT pc.parent_id, pc.db_name, pc.school_id, pc.student_name
FROM   dbo.parent_children pc
JOIN   #parents p ON p.parent_id = pc.parent_id
WHERE  NOT (pc.db_name = @DbName AND pc.school_id = @SchoolId);

BEGIN TRANSACTION;

    DELETE FROM dbo.parent_children
    WHERE  db_name = @DbName AND school_id = @SchoolId;
    PRINT CONCAT('parent_children deleted       : ', @@ROWCOUNT);

    UPDATE t SET t.revoked_at = GETDATE()
    FROM   dbo.parent_refresh_tokens t
    JOIN   #parents p ON p.parent_id = t.parent_id
    WHERE  t.revoked_at IS NULL;
    PRINT CONCAT('refresh tokens revoked        : ', @@ROWCOUNT);

IF @Commit = 1
BEGIN
    COMMIT TRANSACTION;
    PRINT '*** COMMITTED. Parents log in again with OTP; their children are re-linked automatically. ***';
END
ELSE
BEGIN
    ROLLBACK TRANSACTION;
    PRINT '*** PREVIEW — rolled back. Set @Commit = 1 to apply. ***';
END
