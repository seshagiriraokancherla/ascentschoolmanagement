    -- ============================================================
    -- Phase 167 — Admission Enquiries: new status list
    --   Application → Exam Test → Interview → Admission → Drop
    -- Maps existing values:  New, Contacted → Application · Registered → Admission ·
    --                        Closed, Spam → Drop
    -- Note: 'Spam' no longer exists, so the "block repeat enquiries from a Spam-marked
    -- IP/mobile" check (Phase 159) no longer triggers. Rate limits stay in force.
    --
    -- Run once per TENANT DB (ascent_group_{N}) that has admission_enquiries. Idempotent.
    -- Run BEFORE deploying the Phase 167 API, so the staff page never sees the old values.
    -- ============================================================

    IF OBJECT_ID('admission_enquiries') IS NULL
    BEGIN
        PRINT 'admission_enquiries not found — nothing to do.';
        RETURN;
    END

    -- Preview
    SELECT status AS old_status,
        CASE status WHEN 'New' THEN 'Application' WHEN 'Contacted' THEN 'Application'
                    WHEN 'Registered' THEN 'Admission' WHEN 'Closed' THEN 'Drop'
                    WHEN 'Spam' THEN 'Drop' ELSE status END AS new_status,
        COUNT(*) AS enquiries
    FROM admission_enquiries
    GROUP BY status;

    UPDATE admission_enquiries
    SET    status = CASE status WHEN 'New' THEN 'Application' WHEN 'Contacted' THEN 'Application'
                                WHEN 'Registered' THEN 'Admission' WHEN 'Closed' THEN 'Drop'
                                WHEN 'Spam' THEN 'Drop' END
    WHERE  status IN ('New', 'Contacted', 'Registered', 'Closed', 'Spam');
    PRINT 'Enquiry statuses updated: ' + CAST(@@ROWCOUNT AS VARCHAR(10));

    -- Column default 'New' → 'Application' (the API always sets the status, this is a safety net).
    DECLARE @df SYSNAME = (SELECT dc.name FROM sys.default_constraints dc
                        JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
                        WHERE dc.parent_object_id = OBJECT_ID('admission_enquiries') AND c.name = 'status');
    IF @df IS NOT NULL EXEC ('ALTER TABLE admission_enquiries DROP CONSTRAINT ' + @df);
    ALTER TABLE admission_enquiries ADD CONSTRAINT DF_admission_enquiries_status DEFAULT 'Application' FOR status;
    PRINT 'status default is now Application.';
