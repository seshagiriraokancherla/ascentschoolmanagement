-- ============================================================
-- Wake-up call (parent mobile app morning alarm) — Phase 163
-- Run on: each existing tenant DB (ascent_group_{N}). Idempotent.
--
-- One row per school branch. No row, is_enabled = 0, or no sound uploaded
-- = parents of that school get no alarm.
-- wake_time is a plain IST wall-clock time "HH:mm" (no time zone stored —
-- the phone schedules it in Asia/Kolkata explicitly).
-- days = ISO weekday numbers, comma separated (1 = Monday ... 7 = Sunday).
-- No dbo. prefix: hosted tenant tables live in the login's default schema.
-- ============================================================

IF OBJECT_ID('wakeup_call_settings') IS NULL
BEGIN
    CREATE TABLE wakeup_call_settings (
        wakeup_call_id   INT           NOT NULL IDENTITY(1,1),
        school_id        INT           NOT NULL,
        is_enabled       BIT           NOT NULL CONSTRAINT DF_wakeup_call_enabled DEFAULT 0,
        wake_time        VARCHAR(5)    NOT NULL CONSTRAINT DF_wakeup_call_time    DEFAULT '06:00',
        days             VARCHAR(20)   NOT NULL CONSTRAINT DF_wakeup_call_days    DEFAULT '1,2,3,4,5,6',
        sound_path       VARCHAR(300)  NULL,
        sound_file_name  VARCHAR(200)  NULL,
        sound_version    INT           NOT NULL CONSTRAINT DF_wakeup_call_version DEFAULT 0,
        updated_by       VARCHAR(100)  NULL,
        updated_at       DATETIME      NULL,
        CONSTRAINT PK_wakeup_call_settings PRIMARY KEY (wakeup_call_id),
        CONSTRAINT UQ_wakeup_call_school   UNIQUE (school_id)
    );
    PRINT 'wakeup_call_settings created.';
END
ELSE
    PRINT 'wakeup_call_settings already exists — skipped.';
GO
