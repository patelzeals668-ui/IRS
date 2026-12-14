-- Run ONLY on a disposable SQL Server with database PlantReportPilot selected.
-- Emits one synthetic sample per second for a bounded smoke test. No PLC access.
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'PlantReportPilot'
    THROW 51010, 'Select the disposable PlantReportPilot database first.', 1;
IF OBJECT_ID(N'dbo.PilotLiveReadings', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PilotLiveReadings (
        RowId bigint IDENTITY(1,1) PRIMARY KEY,
        LogTime datetime2(3) NOT NULL,
        BARREL_1 decimal(12,3) NOT NULL, BARREL_2 decimal(12,3) NOT NULL,
        BARREL_3 decimal(12,3) NOT NULL, BARREL_4 decimal(12,3) NOT NULL,
        BARREL_5 decimal(12,3) NOT NULL, BARREL_6 decimal(12,3) NOT NULL,
        BARREL_7 decimal(12,3) NOT NULL, BARREL_8 decimal(12,3) NOT NULL,
        BARREL_9 decimal(12,3) NOT NULL
    );
END;
DECLARE @n int = 1;
WHILE @n <= 12
BEGIN
    INSERT dbo.PilotLiveReadings
        (LogTime,BARREL_1,BARREL_2,BARREL_3,BARREL_4,BARREL_5,BARREL_6,BARREL_7,BARREL_8,BARREL_9)
    VALUES (SYSUTCDATETIME(), @n, @n+1, @n+2, @n+3, @n+4, @n+5, @n+6, @n+7, @n+8);
    SET @n += 1;
    IF @n <= 12 WAITFOR DELAY '00:00:01';
END;
