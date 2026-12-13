-- ============================================================================
-- SCHOOL REBUILD — STEP 3 of 4: put the kept receipts, their gateway orders,
-- date-change log and the concessions back on top of the FRESH migration, then
-- switch online payments back ON.
--
-- Run on the school's TENANT DB, AFTER AscentMigration has finished.
--
-- Every saved NAME is resolved to the NEW id:
--   student      : student_unique_id (= legacy StuUnqID) + academic year, else admission no + year
--   fee type     : name + year, else name (latest)
--   term / month : name + year
--   route        : route name (Active row first)
--   payment mode : same name, else the school's online mode (is_online = 1)
--   hostel       : unchanged id (hostels are not migrated)
--
-- @Commit = 0 (default) = PREVIEW: resolves everything, prints what it would
-- insert and anything it could NOT match, then rolls back. Fix / tell me about
-- unmatched rows, then run with @Commit = 1.
-- A receipt whose receipt_no already exists after the migration is SKIPPED
-- (never duplicated).
-- ============================================================================
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @SchoolId INT = 0;      -- <<< SET THIS
DECLARE @Commit   BIT = 0;      -- <<< 0 = preview, 1 = apply

IF @SchoolId <= 0 BEGIN RAISERROR('Set @SchoolId first.', 16, 1); RETURN; END
IF OBJECT_ID('dbo._keep_receipts') IS NULL BEGIN RAISERROR('_keep_receipts not found — step 1 was not run on this DB.', 16, 1); RETURN; END
IF NOT EXISTS (SELECT 1 FROM students WHERE school_id = @SchoolId)
BEGIN RAISERROR('No students for this school — run AscentMigration before this step.', 16, 1); RETURN; END

BEGIN TRANSACTION;

-- ── Resolve receipts ────────────────────────────────────────────────────────
IF OBJECT_ID('tempdb..#r') IS NOT NULL DROP TABLE #r;
SELECT k.*,
       ay.academic_year_id AS new_year_id,
       CAST(NULL AS BIGINT) AS new_student_id,
       CAST(NULL AS INT)    AS new_unique_id,
       CAST(NULL AS INT)    AS new_mode_id,
       CAST(NULL AS INT)    AS new_receipt_id,
       CASE WHEN EXISTS (SELECT 1 FROM fee_receipts x WHERE x.school_id = @SchoolId AND x.receipt_no = k.receipt_no)
            THEN 1 ELSE 0 END AS already_exists
INTO   #r
FROM   dbo._keep_receipts k
LEFT JOIN academic_years ay ON ay.school_id = @SchoolId AND ay.academic_year = k.academic_year
WHERE  k.school_id = @SchoolId;

UPDATE r SET new_student_id = s.student_id, new_unique_id = s.student_unique_id
FROM #r r
CROSS APPLY (SELECT TOP 1 s.student_id, s.student_unique_id FROM students s
             WHERE s.school_id = @SchoolId AND s.academic_year_id = r.new_year_id
               AND ((r.student_unique_id IS NOT NULL AND s.student_unique_id = r.student_unique_id)
                    OR s.admission_no = r.admission_no)
             ORDER BY CASE WHEN s.student_unique_id = r.student_unique_id THEN 0 ELSE 1 END) s;

UPDATE r SET new_mode_id = ISNULL(
         (SELECT TOP 1 pm.payment_mode_id FROM payment_modes pm WHERE pm.school_id = @SchoolId AND pm.mode_name = r.payment_mode_name),
         (SELECT TOP 1 pm.payment_mode_id FROM payment_modes pm WHERE pm.school_id = @SchoolId AND pm.is_online = 1 AND r.payment_mode_is_online = 1))
FROM #r r;

-- ── Resolve line items ──────────────────────────────────────────────────────
IF OBJECT_ID('tempdb..#i') IS NOT NULL DROP TABLE #i;
SELECT i.*, r.new_year_id,
       ft.fee_type_id    AS new_fee_type_id,
       t.term_id         AS new_term_id,
       fp.fee_period_id  AS new_period_id,
       br.route_id       AS new_route_id
INTO   #i
FROM   dbo._keep_receipt_items i
JOIN   #r r ON r.old_receipt_id = i.old_receipt_id
OUTER APPLY (SELECT TOP 1 fee_type_id FROM fee_types WHERE school_id = @SchoolId AND fee_type_name = i.fee_type_name
             ORDER BY CASE WHEN academic_year_id = r.new_year_id THEN 0 ELSE 1 END, academic_year_id DESC) ft
OUTER APPLY (SELECT TOP 1 term_id FROM terms WHERE school_id = @SchoolId AND term_name = i.term_name
             AND academic_year_id = r.new_year_id) t
OUTER APPLY (SELECT TOP 1 fee_period_id FROM fee_periods WHERE school_id = @SchoolId AND period_label = i.period_label
             AND academic_year_id = r.new_year_id) fp
OUTER APPLY (SELECT TOP 1 route_id FROM bus_routes WHERE school_id = @SchoolId AND route_name = i.route_name
             ORDER BY CASE WHEN status = 'Active' THEN 0 ELSE 1 END, route_id DESC) br;

-- ── Problems ────────────────────────────────────────────────────────────────
IF OBJECT_ID('tempdb..#p') IS NOT NULL DROP TABLE #p;
CREATE TABLE #p (receipt_no VARCHAR(30), problem VARCHAR(300));

INSERT #p SELECT receipt_no, 'Academic year "' + ISNULL(academic_year,'?') + '" not found after migration'
          FROM #r WHERE already_exists = 0 AND new_year_id IS NULL;
INSERT #p SELECT receipt_no, 'Student not found (unique id ' + ISNULL(CAST(student_unique_id AS VARCHAR(12)),'-') + ', adm no ' + ISNULL(admission_no,'-') + ')'
          FROM #r WHERE already_exists = 0 AND new_year_id IS NOT NULL AND new_student_id IS NULL;
INSERT #p SELECT receipt_no, 'Payment mode "' + ISNULL(payment_mode_name,'?') + '" not found'
          FROM #r WHERE already_exists = 0 AND new_mode_id IS NULL AND payment_mode_name IS NOT NULL;
INSERT #p SELECT r.receipt_no, 'Fee type "' + i.fee_type_name + '" not found'
          FROM #i i JOIN #r r ON r.old_receipt_id = i.old_receipt_id
          WHERE r.already_exists = 0 AND i.fee_type_name IS NOT NULL AND i.new_fee_type_id IS NULL;
INSERT #p SELECT r.receipt_no, 'Term "' + i.term_name + '" not found for ' + ISNULL(r.academic_year,'?')
          FROM #i i JOIN #r r ON r.old_receipt_id = i.old_receipt_id
          WHERE r.already_exists = 0 AND i.term_name IS NOT NULL AND i.new_term_id IS NULL;
INSERT #p SELECT r.receipt_no, 'Month "' + i.period_label + '" not found for ' + ISNULL(r.academic_year,'?')
          FROM #i i JOIN #r r ON r.old_receipt_id = i.old_receipt_id
          WHERE r.already_exists = 0 AND i.period_label IS NOT NULL AND i.new_period_id IS NULL;
INSERT #p SELECT r.receipt_no, 'Route "' + i.route_name + '" not found'
          FROM #i i JOIN #r r ON r.old_receipt_id = i.old_receipt_id
          WHERE r.already_exists = 0 AND i.route_name IS NOT NULL AND i.new_route_id IS NULL;

PRINT '=== Receipts to restore (already_exists = 1 → skipped) ===';
SELECT r.receipt_no, r.admission_no, r.student_name, r.academic_year, r.new_year_id,
       r.new_student_id, r.new_mode_id, r.total_amount, r.already_exists
FROM #r r ORDER BY r.created_at;

PRINT '=== Line items ===';
SELECT r.receipt_no, i.fee_type_name, i.new_fee_type_id, i.term_name, i.new_term_id,
       i.period_label, i.new_period_id, i.route_name, i.new_route_id, i.hostel_id, i.net_amount
FROM #i i JOIN #r r ON r.old_receipt_id = i.old_receipt_id ORDER BY r.receipt_no;

PRINT '=== PROBLEMS (must be empty before @Commit = 1) ===';
SELECT * FROM #p;

-- ── Insert receipts + items (only when nothing is unmatched) ────────────────
IF NOT EXISTS (SELECT 1 FROM #p)
BEGIN
    DECLARE @old INT, @new INT;
    DECLARE cur CURSOR LOCAL FAST_FORWARD FOR
        SELECT old_receipt_id FROM #r WHERE already_exists = 0 ORDER BY created_at;
    OPEN cur; FETCH NEXT FROM cur INTO @old;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        INSERT INTO fee_receipts (receipt_no, student_id, student_unique_id, academic_year_id, payment_date,
                                  total_amount, payment_mode_id, cheque_no, cheque_date, bank_name, status,
                                  cancelled_by, cancelled_at, cancel_reason, remarks, source, school_id,
                                  created_by, created_at, machine_id)
        SELECT receipt_no, new_student_id, new_unique_id, new_year_id, payment_date,
               total_amount, new_mode_id, cheque_no, cheque_date, bank_name, status,
               cancelled_by, cancelled_at, cancel_reason, remarks, source, @SchoolId,
               created_by, created_at, machine_id
        FROM #r WHERE old_receipt_id = @old;

        SET @new = CAST(SCOPE_IDENTITY() AS INT);
        UPDATE #r SET new_receipt_id = @new WHERE old_receipt_id = @old;

        INSERT INTO fee_receipt_items (receipt_id, fee_type_id, term_id, fee_period_id, bus_route_id, hostel_id,
                                       amount, concession_amount, net_amount, school_id)
        SELECT @new, new_fee_type_id, new_term_id, new_period_id, new_route_id, hostel_id,
               amount, concession_amount, net_amount, @SchoolId
        FROM #i WHERE old_receipt_id = @old;

        FETCH NEXT FROM cur INTO @old;
    END
    CLOSE cur; DEALLOCATE cur;

    -- Date-change log
    INSERT INTO fee_receipt_date_changes (receipt_id, school_id, old_payment_date, new_payment_date, reason,
                                          changed_by_user_id, changed_by_name, changed_at)
    SELECT r.new_receipt_id, @SchoolId, d.old_payment_date, d.new_payment_date, d.reason,
           d.changed_by_user_id, d.changed_by_name, d.changed_at
    FROM dbo._keep_receipt_date_changes d JOIN #r r ON r.old_receipt_id = d.old_receipt_id
    WHERE r.new_receipt_id IS NOT NULL;
    PRINT CONCAT('date changes restored  : ', @@ROWCOUNT);

    -- Gateway orders (Paid ones re-linked to their receipt; others kept as-is)
    INSERT INTO payment_gateway_orders (gateway_name, external_order_id, amount, student_id, academic_year_id,
                                        payment_mode_id, payload_json, created_by, status, payment_id,
                                        receipt_id, school_id, created_at)
    SELECT o.gateway_name, o.external_order_id, o.amount, st.student_id, ay.academic_year_id,
           ISNULL((SELECT TOP 1 payment_mode_id FROM payment_modes WHERE school_id = @SchoolId AND mode_name = o.payment_mode_name),
                  (SELECT TOP 1 payment_mode_id FROM payment_modes WHERE school_id = @SchoolId AND is_online = 1)),
           o.payload_json, o.created_by, o.status, o.payment_id,
           ISNULL(r.new_receipt_id,
                  (SELECT TOP 1 x.receipt_id FROM fee_receipts x JOIN #r rr ON rr.receipt_no = x.receipt_no
                   WHERE rr.old_receipt_id = o.old_receipt_id AND x.school_id = @SchoolId)),
           @SchoolId, o.created_at
    FROM dbo._keep_gateway_orders o
    JOIN academic_years ay ON ay.school_id = @SchoolId AND ay.academic_year = o.academic_year
    CROSS APPLY (SELECT TOP 1 s.student_id FROM students s
                 WHERE s.school_id = @SchoolId AND s.academic_year_id = ay.academic_year_id
                   AND (s.student_unique_id = o.student_unique_id OR s.admission_no = o.admission_no)
                 ORDER BY CASE WHEN s.student_unique_id = o.student_unique_id THEN 0 ELSE 1 END) st
    LEFT JOIN #r r ON r.old_receipt_id = o.old_receipt_id
    WHERE o.school_id = @SchoolId
      AND NOT EXISTS (SELECT 1 FROM payment_gateway_orders x WHERE x.school_id = @SchoolId AND x.external_order_id = o.external_order_id);
    PRINT CONCAT('gateway orders restored: ', @@ROWCOUNT, ' of ', (SELECT COUNT(*) FROM dbo._keep_gateway_orders));
END

-- ── Concessions ─────────────────────────────────────────────────────────────
IF OBJECT_ID('tempdb..#c') IS NOT NULL DROP TABLE #c;
SELECT c.*, ay.academic_year_id AS new_year_id, st.student_id AS new_student_id, st.student_unique_id AS new_unique_id,
       ft.fee_type_id AS new_fee_type_id, br.route_id AS new_route_id,
       t.term_id AS new_term_id, fp.fee_period_id AS new_period_id
INTO   #c
FROM   dbo._keep_concessions c
LEFT JOIN academic_years ay ON ay.school_id = @SchoolId AND ay.academic_year = c.academic_year
OUTER APPLY (SELECT TOP 1 s.student_id, s.student_unique_id FROM students s
             WHERE s.school_id = @SchoolId AND s.academic_year_id = ay.academic_year_id
               AND (s.student_unique_id = c.student_unique_id OR s.admission_no = c.admission_no)
             ORDER BY CASE WHEN s.student_unique_id = c.student_unique_id THEN 0 ELSE 1 END) st
OUTER APPLY (SELECT TOP 1 fee_type_id FROM fee_types WHERE school_id = @SchoolId AND fee_type_name = c.fee_type_name
             ORDER BY CASE WHEN academic_year_id = ay.academic_year_id THEN 0 ELSE 1 END, academic_year_id DESC) ft
OUTER APPLY (SELECT TOP 1 route_id FROM bus_routes WHERE school_id = @SchoolId AND route_name = c.route_name
             ORDER BY CASE WHEN status = 'Active' THEN 0 ELSE 1 END, route_id DESC) br
OUTER APPLY (SELECT TOP 1 term_id FROM terms WHERE school_id = @SchoolId AND term_name = c.term_name
             AND academic_year_id = ay.academic_year_id) t
OUTER APPLY (SELECT TOP 1 fee_period_id FROM fee_periods WHERE school_id = @SchoolId AND period_label = c.period_label
             AND academic_year_id = ay.academic_year_id) fp
WHERE c.school_id = @SchoolId;

PRINT '=== Concessions that could NOT be matched (not restored) ===';
SELECT admission_no, student_name, academic_year, fee_type_name, route_name, term_name, period_label, amount, status,
       CASE WHEN new_year_id IS NULL THEN 'year' WHEN new_student_id IS NULL THEN 'student'
            WHEN fee_type_name IS NOT NULL AND new_fee_type_id IS NULL THEN 'fee type'
            WHEN route_name IS NOT NULL AND new_route_id IS NULL THEN 'route'
            WHEN term_name IS NOT NULL AND new_term_id IS NULL THEN 'term'
            WHEN period_label IS NOT NULL AND new_period_id IS NULL THEN 'month' END AS missing
FROM #c
WHERE new_year_id IS NULL OR new_student_id IS NULL
   OR (fee_type_name IS NOT NULL AND new_fee_type_id IS NULL)
   OR (route_name   IS NOT NULL AND new_route_id    IS NULL)
   OR (term_name    IS NOT NULL AND new_term_id     IS NULL)
   OR (period_label IS NOT NULL AND new_period_id   IS NULL);

INSERT INTO fee_concessions (school_id, academic_year_id, student_id, student_unique_id, fee_type_id, bus_route_id,
                             hostel_id, term_id, fee_period_id, concession_type, amount, remarks, receipt_no,
                             status, created_by, created_at)
SELECT @SchoolId, new_year_id, new_student_id, new_unique_id, new_fee_type_id, new_route_id,
       hostel_id, new_term_id, new_period_id, concession_type, amount, remarks, receipt_no,
       status, created_by, created_at
FROM #c c
WHERE new_year_id IS NOT NULL AND new_student_id IS NOT NULL
  AND NOT (fee_type_name IS NOT NULL AND new_fee_type_id IS NULL)
  AND NOT (route_name   IS NOT NULL AND new_route_id    IS NULL)
  AND NOT (term_name    IS NOT NULL AND new_term_id     IS NULL)
  AND NOT (period_label IS NOT NULL AND new_period_id   IS NULL)
  -- never duplicate an active concession (unique indexes)
  AND NOT (c.status = 'Active' AND EXISTS (
        SELECT 1 FROM fee_concessions x
        WHERE x.school_id = @SchoolId AND x.student_id = c.new_student_id AND x.status = 'Active'
          AND ISNULL(x.fee_type_id,0)   = ISNULL(c.new_fee_type_id,0)
          AND ISNULL(x.bus_route_id,0)  = ISNULL(c.new_route_id,0)
          AND ISNULL(x.hostel_id,0)     = ISNULL(c.hostel_id,0)
          AND ISNULL(x.term_id,0)       = ISNULL(c.new_term_id,0)
          AND ISNULL(x.fee_period_id,0) = ISNULL(c.new_period_id,0)));
PRINT CONCAT('concessions restored   : ', @@ROWCOUNT, ' of ', (SELECT COUNT(*) FROM #c));

-- ── Finish ──────────────────────────────────────────────────────────────────
IF EXISTS (SELECT 1 FROM #p)
BEGIN
    ROLLBACK TRANSACTION;
    PRINT '*** Unmatched receipt data (see PROBLEMS) — rolled back, nothing restored. ***';
    RETURN;
END

IF @Commit = 1
BEGIN
    -- Online payments back ON (only the gateways that were on before step 1)
    IF OBJECT_ID('dbo._keep_gateway_state') IS NOT NULL
        UPDATE g SET is_active = 1
        FROM gateway_configs g JOIN dbo._keep_gateway_state k ON k.gateway_config_id = g.gateway_config_id
        WHERE k.is_active = 1;
    COMMIT TRANSACTION;
    PRINT '*** COMMITTED — receipts restored and online payments switched back ON. Now run step 4 on ascent_master. ***';
END
ELSE
BEGIN
    ROLLBACK TRANSACTION;
    PRINT '*** PREVIEW — rolled back. If PROBLEMS is empty and the lists look right, set @Commit = 1. ***';
END
