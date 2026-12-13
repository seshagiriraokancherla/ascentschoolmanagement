-- ============================================================
-- Razorpay Route — split settlement to linked accounts (Phase 156)
-- Run once per tenant DB (ascent_group_{N}). Idempotent.
--
-- NOT load-bearing: the API checks whether these tables exist and, when they don't,
-- behaves exactly as before (no split). Run it on a school's DB before configuring
-- Settings → Payment Gateway → Split Settlement for that school.
-- ============================================================

-- 57. gateway_route_accounts — Razorpay linked accounts (acc_xxx) of the school
IF OBJECT_ID('gateway_route_accounts', 'U') IS NULL
BEGIN
    CREATE TABLE gateway_route_accounts (
        route_account_id     INT           NOT NULL IDENTITY(1,1),
        school_id            INT           NOT NULL,
        account_name         VARCHAR(100)  NOT NULL,          -- e.g. "Tuition 6th-10th"
        razorpay_account_id  VARCHAR(50)   NOT NULL,          -- acc_xxxxxxxxxxxxxx
        bank_account_no      VARCHAR(30)   NULL,              -- reference only
        is_active            BIT           NOT NULL DEFAULT 1,
        created_by           VARCHAR(100)  NULL,
        created_at           DATETIME      NOT NULL DEFAULT CAST(SYSDATETIMEOFFSET() AT TIME ZONE 'India Standard Time' AS DATETIME),
        CONSTRAINT PK_gateway_route_accounts PRIMARY KEY (route_account_id),
        CONSTRAINT UQ_gra_school_acc UNIQUE (school_id, razorpay_account_id)
    );
    PRINT 'gateway_route_accounts created.';
END
ELSE PRINT 'gateway_route_accounts already exists — skipped.';
GO

-- 58. gateway_route_rules — which linked account receives a fee line
--     category: FeeType (matched by fee type NAME — fee_types repeat per academic year)
--               Transport (bus fee lines) | Hostel (hostel fee lines)
IF OBJECT_ID('gateway_route_rules', 'U') IS NULL
BEGIN
    CREATE TABLE gateway_route_rules (
        route_rule_id     INT           NOT NULL IDENTITY(1,1),
        school_id         INT           NOT NULL,
        category          VARCHAR(10)   NOT NULL,             -- FeeType | Transport | Hostel
        fee_type_name     VARCHAR(100)  NULL,                 -- FeeType rules only; NULL = any fee type
        route_account_id  INT           NOT NULL,
        created_at        DATETIME      NOT NULL DEFAULT CAST(SYSDATETIMEOFFSET() AT TIME ZONE 'India Standard Time' AS DATETIME),
        CONSTRAINT PK_gateway_route_rules PRIMARY KEY (route_rule_id),
        CONSTRAINT FK_grr_account FOREIGN KEY (route_account_id) REFERENCES gateway_route_accounts(route_account_id),
        CONSTRAINT CK_grr_category CHECK (category IN ('FeeType', 'Transport', 'Hostel'))
    );
    CREATE INDEX IX_grr_school ON gateway_route_rules (school_id);
    PRINT 'gateway_route_rules created.';
END
ELSE PRINT 'gateway_route_rules already exists — skipped.';
GO

-- 59. gateway_route_rule_classes — classes a rule applies to (no rows = all classes)
IF OBJECT_ID('gateway_route_rule_classes', 'U') IS NULL
BEGIN
    CREATE TABLE gateway_route_rule_classes (
        route_rule_id  INT NOT NULL,
        class_id       INT NOT NULL,
        CONSTRAINT PK_gateway_route_rule_classes PRIMARY KEY (route_rule_id, class_id),
        CONSTRAINT FK_grrc_rule  FOREIGN KEY (route_rule_id) REFERENCES gateway_route_rules(route_rule_id),
        CONSTRAINT FK_grrc_class FOREIGN KEY (class_id)      REFERENCES classes(class_id)
    );
    PRINT 'gateway_route_rule_classes created.';
END
ELSE PRINT 'gateway_route_rule_classes already exists — skipped.';
GO

-- 60. gateway_route_settings — who bears Razorpay's charges (one row per school)
--     Parent = student's parent pays the charges (customer fee bearer) → full amounts transferred
--              inside the order, automatically on capture.
--     School = charges deducted from deduct_account_id's share → transfers created after capture
--              using the payment's actual fee.
IF OBJECT_ID('gateway_route_settings', 'U') IS NULL
BEGIN
    CREATE TABLE gateway_route_settings (
        school_id          INT           NOT NULL,
        charges_borne_by   VARCHAR(10)   NOT NULL DEFAULT 'Parent',
        deduct_account_id  INT           NULL,
        updated_by         VARCHAR(100)  NULL,
        updated_at         DATETIME      NULL,
        CONSTRAINT PK_gateway_route_settings PRIMARY KEY (school_id),
        CONSTRAINT FK_grs_deduct_account FOREIGN KEY (deduct_account_id) REFERENCES gateway_route_accounts(route_account_id),
        CONSTRAINT CK_grs_bearer CHECK (charges_borne_by IN ('Parent', 'School'))
    );
    PRINT 'gateway_route_settings created.';
END
ELSE PRINT 'gateway_route_settings already exists — skipped.';
GO

-- 61. gateway_route_transfers — audit of the split sent for each gateway order
--     mode:   Order (transfers inside the Razorpay order) | AfterCapture (created after payment)
--     status: Sent (in order) | Pending (after-capture, not yet done) | Done | Failed
IF OBJECT_ID('gateway_route_transfers', 'U') IS NULL
BEGIN
    CREATE TABLE gateway_route_transfers (
        route_transfer_id  INT            NOT NULL IDENTITY(1,1),
        gateway_order_id   INT            NOT NULL,
        school_id          INT            NOT NULL,
        mode               VARCHAR(20)    NOT NULL,
        status             VARCHAR(20)    NOT NULL,
        plan_json          NVARCHAR(MAX)  NOT NULL,           -- [{ accountId, razorpayAccountId, name, amountPaise, lines[] }]
        unassigned_paise   BIGINT         NOT NULL DEFAULT 0, -- lines with no rule → stays in main account
        fee_paise          BIGINT         NULL,               -- Razorpay fee+GST (AfterCapture only)
        response_json      NVARCHAR(MAX)  NULL,
        error              VARCHAR(500)   NULL,
        created_at         DATETIME       NOT NULL DEFAULT CAST(SYSDATETIMEOFFSET() AT TIME ZONE 'India Standard Time' AS DATETIME),
        updated_at         DATETIME       NULL,
        CONSTRAINT PK_gateway_route_transfers PRIMARY KEY (route_transfer_id),
        CONSTRAINT FK_grt_order FOREIGN KEY (gateway_order_id) REFERENCES payment_gateway_orders(gateway_order_id),
        CONSTRAINT UQ_grt_order UNIQUE (gateway_order_id)
    );
    PRINT 'gateway_route_transfers created.';
END
ELSE PRINT 'gateway_route_transfers already exists — skipped.';
GO
