-- ============================================================
-- Phase 165 — student_lookup_values (school-editable Nationality / Religion / Caste Code)
-- Run once per TENANT DB (ascent_group_{N}). Idempotent.
--
-- Creates the table only. Each school's default values are added by the API the first
-- time the student form or Master Data → Student Lookups reads them, so no school id is
-- needed here. Not load-bearing: until this runs the form shows the standard lists
-- (read-only) and Master Data → Student Lookups can't save.
--
-- To also tidy existing student values, run student_lookup_cleanup.sql afterwards.
-- ============================================================

IF OBJECT_ID('student_lookup_values') IS NULL
BEGIN
    CREATE TABLE student_lookup_values (
        lookup_id      INT           NOT NULL IDENTITY(1,1),
        school_id      INT           NOT NULL,
        category       VARCHAR(20)   NOT NULL,            -- Nationality | Religion | CasteCode
        value          VARCHAR(20)   NOT NULL,            -- text written to the students column
        display_order  INT           NOT NULL CONSTRAINT DF_slv_order  DEFAULT 0,
        status         VARCHAR(10)   NOT NULL CONSTRAINT DF_slv_status DEFAULT 'Active',
        created_by     VARCHAR(100)  NULL,
        created_at     DATETIME      NOT NULL CONSTRAINT DF_slv_created
                       DEFAULT CAST(SYSDATETIMEOFFSET() AT TIME ZONE 'India Standard Time' AS DATETIME),
        CONSTRAINT PK_student_lookup_values PRIMARY KEY (lookup_id),
        CONSTRAINT UQ_student_lookup_values UNIQUE (school_id, category, value)
    );
    PRINT 'student_lookup_values created.';
END
ELSE
    PRINT 'student_lookup_values already exists — skipped.';
GO
