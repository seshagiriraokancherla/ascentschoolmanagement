-- ============================================================
-- Admission Enquiry form (Phase 159) — tenant tables 62-63
--   admission_enquiries          : one row per public enquiry (+ office-use fields)
--   admission_enquiry_siblings   : up to 3 siblings per enquiry
-- Idempotent. Run once per tenant DB BEFORE using the enquiry form
-- (the public form and the staff Enquiries page both need these tables).
-- No dbo. prefix — hosted tenant DBs keep tables in the login's default schema.
-- ============================================================

IF OBJECT_ID('admission_enquiries', 'U') IS NULL
BEGIN
    CREATE TABLE admission_enquiries (
        enquiry_id            INT             NOT NULL IDENTITY(1,1),
        enquiry_no            VARCHAR(20)     NOT NULL,
        school_id             INT             NOT NULL,
        academic_year_id      INT             NULL,
        class_id              INT             NULL,
        enquiry_for           VARCHAR(20)     NOT NULL DEFAULT 'New Admission',   -- New Admission | Other
        enquiry_for_other     VARCHAR(200)    NULL,
        -- A) Student
        student_name          VARCHAR(100)    NOT NULL,
        father_name           VARCHAR(100)    NOT NULL,
        mother_name           VARCHAR(100)    NULL,
        gender                VARCHAR(10)     NULL,
        date_of_birth         DATE            NULL,
        father_mobile         VARCHAR(15)     NOT NULL,
        father_email          VARCHAR(100)    NULL,
        mother_mobile         VARCHAR(15)     NULL,
        mother_email          VARCHAR(100)    NULL,
        -- B) Address
        address               VARCHAR(300)    NULL,
        area                  VARCHAR(100)    NULL,
        city                  VARCHAR(60)     NULL,
        state                 VARCHAR(60)     NULL,
        pin_code              VARCHAR(10)     NULL,
        country               VARCHAR(60)     NULL,
        -- C) Present school
        present_school        VARCHAR(150)    NULL,
        present_grade         VARCHAR(30)     NULL,
        present_board         VARCHAR(20)     NULL,
        present_board_other   VARCHAR(50)     NULL,
        present_school_city   VARCHAR(60)     NULL,
        -- D) How did you come to know about us
        sources               VARCHAR(300)    NULL,   -- comma-separated
        employee_reference    VARCHAR(100)    NULL,
        source_other          VARCHAR(200)    NULL,
        -- E) Siblings
        sibling_count         TINYINT         NOT NULL DEFAULT 0,
        consent               BIT             NOT NULL DEFAULT 0,
        -- Office use only (staff)
        status                VARCHAR(15)     NOT NULL DEFAULT 'New',   -- New | Contacted | Registered | Closed | Spam
        enquiry_date          DATE            NULL,
        attended_by           VARCHAR(100)    NULL,
        counselor_remarks     VARCHAR(1000)   NULL,
        registered            BIT             NULL,
        registration_no       VARCHAR(50)     NULL,
        assessment_date       DATE            NULL,
        assessment_attended_by VARCHAR(100)   NULL,
        principal_remarks     VARCHAR(1000)   NULL,
        -- Audit / abuse control
        submitted_ip          VARCHAR(45)     NULL,
        user_agent            VARCHAR(300)    NULL,
        created_at            DATETIME        NOT NULL
            CONSTRAINT DF_admission_enquiries_created_at
            DEFAULT CAST(SYSDATETIMEOFFSET() AT TIME ZONE 'India Standard Time' AS DATETIME),
        updated_by            VARCHAR(100)    NULL,
        updated_at            DATETIME        NULL,
        CONSTRAINT PK_admission_enquiries PRIMARY KEY (enquiry_id),
        CONSTRAINT UQ_admission_enquiries_no UNIQUE (school_id, enquiry_no),
        CONSTRAINT FK_admission_enquiries_class FOREIGN KEY (class_id) REFERENCES classes(class_id),
        CONSTRAINT FK_admission_enquiries_year  FOREIGN KEY (academic_year_id) REFERENCES academic_years(academic_year_id)
    );
    CREATE INDEX IX_admission_enquiries_school_created ON admission_enquiries (school_id, created_at DESC);
    CREATE INDEX IX_admission_enquiries_ip_created     ON admission_enquiries (submitted_ip, created_at);
    CREATE INDEX IX_admission_enquiries_mobile_created ON admission_enquiries (father_mobile, created_at);
    PRINT 'Created admission_enquiries';
END
ELSE PRINT 'admission_enquiries already exists — skipped';
GO

IF OBJECT_ID('admission_enquiry_siblings', 'U') IS NULL
BEGIN
    CREATE TABLE admission_enquiry_siblings (
        sibling_id        INT           NOT NULL IDENTITY(1,1),
        enquiry_id        INT           NOT NULL,
        full_name         VARCHAR(100)  NOT NULL,
        gender            VARCHAR(10)   NULL,
        date_of_birth     DATE          NULL,
        current_school    VARCHAR(150)  NULL,
        grade             VARCHAR(30)   NULL,
        CONSTRAINT PK_admission_enquiry_siblings PRIMARY KEY (sibling_id),
        CONSTRAINT FK_admission_enquiry_siblings_enquiry
            FOREIGN KEY (enquiry_id) REFERENCES admission_enquiries(enquiry_id) ON DELETE CASCADE
    );
    CREATE INDEX IX_admission_enquiry_siblings_enquiry ON admission_enquiry_siblings (enquiry_id);
    PRINT 'Created admission_enquiry_siblings';
END
ELSE PRINT 'admission_enquiry_siblings already exists — skipped';
GO
