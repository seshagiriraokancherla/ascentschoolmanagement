-- ============================================================================
-- SCHOOL REBUILD — STEP 1 of 4: inventory + back up the receipts made in the
-- new app (parent portal / school web app) + switch online payments OFF.
--
-- Run on the school's TENANT DB (ascent_group_{N}). Set @SchoolId below.
--
-- What it does
--   A. Prints a row count for every table the wipe (step 2) would touch, so you
--      can see what the school actually has. Step 2 REFUSES to run if any table
--      it does not know how to keep (attendance, marks, homework, class subjects,
--      exam master, calendar, …) has rows — send me the counts if that happens.
--   B. Copies every receipt with source = 'webapp' (created in the new app —
--      parent portal + web collection; legacy/migrated receipts are NOT copied,
--      the fresh migration brings those back) into _keep_* tables, storing NAMES
--      instead of ids (student by student_unique_id + admission no, academic year,
--      fee type, term / month, route, payment mode). Also copies their gateway
--      orders, their date-change log, and every ACTIVE + CANCELLED concession.
--   C. Remembers which payment gateways were active and switches them OFF, so no
--      parent can pay while the data is being rebuilt. Step 3 switches them back.
--
-- Safe to re-run: the _keep_* tables are dropped and rebuilt each time.
-- Nothing is deleted from the school's data by this script.
-- ============================================================================
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @SchoolId INT = 0;          -- <<< SET THIS (schools.school_id of the branch)

IF @SchoolId <= 0 BEGIN RAISERROR('Set @SchoolId first.', 16, 1); RETURN; END

-- ── A. Inventory ────────────────────────────────────────────────────────────
PRINT '=== Inventory for school_id ' + CAST(@SchoolId AS VARCHAR(10)) + ' ===';
SELECT t.tbl AS [table], t.cnt AS [rows], t.note
FROM (
          SELECT 'fee_receipts (all)'           tbl, (SELECT COUNT(*) FROM fee_receipts WHERE school_id = @SchoolId) cnt, 'migrated + new-app receipts' note
UNION ALL SELECT 'fee_receipts (webapp = kept)',      (SELECT COUNT(*) FROM fee_receipts WHERE school_id = @SchoolId AND source = 'webapp'), 'these are backed up and restored'
UNION ALL SELECT 'payment_gateway_orders',            (SELECT COUNT(*) FROM payment_gateway_orders WHERE school_id = @SchoolId), 'orders of kept receipts are restored'
UNION ALL SELECT 'fee_concessions',                   (SELECT COUNT(*) FROM fee_concessions WHERE school_id = @SchoolId), 'backed up and restored'
UNION ALL SELECT 'fee_receipt_date_changes',          (SELECT COUNT(*) FROM fee_receipt_date_changes WHERE school_id = @SchoolId), 'kept for restored receipts'
UNION ALL SELECT 'students',                          (SELECT COUNT(*) FROM students WHERE school_id = @SchoolId), 'replaced by migration'
-- Tables step 2 will NOT wipe — must be 0 (or step 2 stops):
UNION ALL SELECT '!student_attendance',               (SELECT COUNT(*) FROM student_attendance WHERE school_id = @SchoolId), 'must be 0'
UNION ALL SELECT '!student_marks',                    (SELECT COUNT(*) FROM student_marks WHERE school_id = @SchoolId), 'must be 0'
UNION ALL SELECT '!student_mobile_accounts',          (SELECT COUNT(*) FROM student_mobile_accounts WHERE school_id = @SchoolId), 'must be 0'
UNION ALL SELECT '!homework',                         (SELECT COUNT(*) FROM homework WHERE school_id = @SchoolId), 'must be 0'
UNION ALL SELECT '!class_subjects',                   (SELECT COUNT(*) FROM class_subjects WHERE school_id = @SchoolId), 'must be 0'
UNION ALL SELECT '!class_teacher_assignments',        (SELECT COUNT(*) FROM class_teacher_assignments WHERE school_id = @SchoolId), 'must be 0'
UNION ALL SELECT '!exam_master',                      (SELECT COUNT(*) FROM exam_master WHERE school_id = @SchoolId), 'must be 0'
UNION ALL SELECT '!hostel_fee_structures',            (SELECT COUNT(*) FROM hostel_fee_structures WHERE school_id = @SchoolId), 'must be 0'
UNION ALL SELECT '!calendar_events (with a year)',    (SELECT COUNT(*) FROM calendar_events WHERE school_id = @SchoolId AND academic_year_id IS NOT NULL), 'must be 0'
UNION ALL SELECT '!announcements (class-scoped)',     (SELECT COUNT(*) FROM announcements WHERE school_id = @SchoolId AND class_id IS NOT NULL), 'must be 0'
UNION ALL SELECT '!school_events (class-scoped)',     (SELECT COUNT(*) FROM school_events WHERE school_id = @SchoolId AND class_id IS NOT NULL), 'must be 0'
) t;

-- ── B. Back up ──────────────────────────────────────────────────────────────
IF OBJECT_ID('dbo._keep_receipt_items')        IS NOT NULL DROP TABLE dbo._keep_receipt_items;
IF OBJECT_ID('dbo._keep_receipt_date_changes') IS NOT NULL DROP TABLE dbo._keep_receipt_date_changes;
IF OBJECT_ID('dbo._keep_gateway_orders')       IS NOT NULL DROP TABLE dbo._keep_gateway_orders;
IF OBJECT_ID('dbo._keep_receipts')             IS NOT NULL DROP TABLE dbo._keep_receipts;
IF OBJECT_ID('dbo._keep_concessions')          IS NOT NULL DROP TABLE dbo._keep_concessions;

-- Receipts (header)
SELECT r.receipt_id        AS old_receipt_id,
       r.school_id,
       r.receipt_no,
       ISNULL(r.student_unique_id, s.student_unique_id) AS student_unique_id,
       s.admission_no,
       s.student_name,
       ay.academic_year,
       r.payment_date, r.total_amount,
       pm.mode_name        AS payment_mode_name,
       pm.is_online        AS payment_mode_is_online,
       r.cheque_no, r.cheque_date, r.bank_name,
       r.status, r.cancelled_by, r.cancelled_at, r.cancel_reason,
       r.remarks, r.source, r.created_by, r.created_at, r.machine_id
INTO   dbo._keep_receipts
FROM   fee_receipts r
JOIN   students s              ON s.student_id = r.student_id
LEFT JOIN academic_years ay    ON ay.academic_year_id = r.academic_year_id
LEFT JOIN payment_modes pm     ON pm.payment_mode_id  = r.payment_mode_id
WHERE  r.school_id = @SchoolId AND r.source = 'webapp';

-- Receipt line items
SELECT ri.receipt_id      AS old_receipt_id,
       ft.fee_type_name,
       t.term_name,
       fp.period_label,
       br.route_name,
       ri.hostel_id,                       -- hostels are NOT migrated, so the id stays valid
       ri.amount, ri.concession_amount, ri.net_amount
INTO   dbo._keep_receipt_items
FROM   fee_receipt_items ri
JOIN   dbo._keep_receipts k   ON k.old_receipt_id = ri.receipt_id
LEFT JOIN fee_types   ft      ON ft.fee_type_id   = ri.fee_type_id
LEFT JOIN terms       t       ON t.term_id        = ri.term_id
LEFT JOIN fee_periods fp      ON fp.fee_period_id = ri.fee_period_id
LEFT JOIN bus_routes  br      ON br.route_id      = ri.bus_route_id;

-- Gateway orders belonging to the kept receipts (+ any still Pending, so nothing is lost)
SELECT o.gateway_order_id  AS old_gateway_order_id,
       o.receipt_id        AS old_receipt_id,
       o.gateway_name, o.external_order_id, o.amount,
       s.student_unique_id, s.admission_no,
       ay.academic_year,
       pm.mode_name        AS payment_mode_name,
       o.payload_json, o.created_by, o.status, o.payment_id, o.school_id, o.created_at
INTO   dbo._keep_gateway_orders
FROM   payment_gateway_orders o
JOIN   students s              ON s.student_id = o.student_id
LEFT JOIN academic_years ay    ON ay.academic_year_id = o.academic_year_id
LEFT JOIN payment_modes pm     ON pm.payment_mode_id  = o.payment_mode_id
WHERE  o.school_id = @SchoolId;

-- Date-change log of the kept receipts
SELECT dc.receipt_id AS old_receipt_id, dc.school_id,
       dc.old_payment_date, dc.new_payment_date, dc.reason,
       dc.changed_by_user_id, dc.changed_by_name, dc.changed_at
INTO   dbo._keep_receipt_date_changes
FROM   fee_receipt_date_changes dc
JOIN   dbo._keep_receipts k ON k.old_receipt_id = dc.receipt_id;

-- Concessions (all of them — the migration does not bring concessions back)
SELECT c.concession_id     AS old_concession_id,
       c.school_id,
       ISNULL(c.student_unique_id, s.student_unique_id) AS student_unique_id,
       s.admission_no, s.student_name,
       ay.academic_year,
       ft.fee_type_name,
       br.route_name,
       c.hostel_id,
       t.term_name,
       fp.period_label,
       c.concession_type, c.amount, c.remarks, c.receipt_no, c.status,
       c.created_by, c.created_at
INTO   dbo._keep_concessions
FROM   fee_concessions c
JOIN   students s           ON s.student_id = c.student_id
LEFT JOIN academic_years ay ON ay.academic_year_id = c.academic_year_id
LEFT JOIN fee_types   ft    ON ft.fee_type_id   = c.fee_type_id
LEFT JOIN bus_routes  br    ON br.route_id      = c.bus_route_id
LEFT JOIN terms       t     ON t.term_id        = c.term_id
LEFT JOIN fee_periods fp    ON fp.fee_period_id = c.fee_period_id
WHERE c.school_id = @SchoolId;

-- ── C. Switch online payments OFF (remember what was on) ───────────────────
IF OBJECT_ID('dbo._keep_gateway_state') IS NULL
BEGIN
    -- Only captured the FIRST time, so a re-run doesn't record "all off" as the original state.
    SELECT gateway_config_id, is_active
    INTO   dbo._keep_gateway_state
    FROM   gateway_configs
    WHERE  school_id = @SchoolId OR school_id IS NULL;
END

UPDATE gateway_configs SET is_active = 0
WHERE  gateway_config_id IN (SELECT gateway_config_id FROM dbo._keep_gateway_state WHERE is_active = 1);
PRINT 'Online payments switched OFF for this school (parent portal + web online collection).';

-- ── Show what was kept ───────────────────────────────────────────────────────
PRINT '=== Receipts kept ===';
SELECT old_receipt_id, receipt_no, admission_no, student_name, student_unique_id, academic_year,
       payment_date, total_amount, payment_mode_name, status, created_by, created_at
FROM dbo._keep_receipts ORDER BY created_at;

SELECT k.receipt_no, i.fee_type_name, i.term_name, i.period_label, i.route_name, i.hostel_id,
       i.amount, i.concession_amount, i.net_amount
FROM dbo._keep_receipt_items i JOIN dbo._keep_receipts k ON k.old_receipt_id = i.old_receipt_id
ORDER BY k.receipt_no;

SELECT old_gateway_order_id, old_receipt_id, gateway_name, external_order_id, amount, status, payment_id, admission_no
FROM dbo._keep_gateway_orders ORDER BY created_at;

SELECT COUNT(*) AS concessions_kept FROM dbo._keep_concessions;
SELECT COUNT(*) AS date_changes_kept FROM dbo._keep_receipt_date_changes;
