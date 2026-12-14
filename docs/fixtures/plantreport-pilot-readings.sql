-- Disposable SQL Server fixture only. First create a dedicated database named
-- PlantReportPilot in a test SQL instance and select it in SSMS. This script
-- refuses every other database and never alters existing records.
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'PlantReportPilot'
    THROW 51001, 'Select the disposable PlantReportPilot database first.', 1;

IF OBJECT_ID(N'dbo.PilotReadings', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PilotReadings (
        RowId bigint IDENTITY(1,1) PRIMARY KEY,
        LogTime datetime2(3) NOT NULL,
        BARREL_1 decimal(12,3) NOT NULL, BARREL_2 decimal(12,3) NOT NULL,
        BARREL_3 decimal(12,3) NOT NULL, BARREL_4 decimal(12,3) NOT NULL,
        BARREL_5 decimal(12,3) NOT NULL, BARREL_6 decimal(12,3) NOT NULL,
        BARREL_7 decimal(12,3) NOT NULL, BARREL_8 decimal(12,3) NOT NULL,
        BARREL_9 decimal(12,3) NOT NULL
    );
END;
IF EXISTS (SELECT 1 FROM dbo.PilotReadings)
    THROW 51002, 'The fixture already contains rows. Use the existing data or a new disposable SQL instance.', 1;

DECLARE @BaseTime datetime2(3) = DATEADD(second,-504,SYSUTCDATETIME());
DECLARE @i int = 1;
WHILE @i <= 503
BEGIN
    INSERT dbo.PilotReadings
        (LogTime,BARREL_1,BARREL_2,BARREL_3,BARREL_4,BARREL_5,BARREL_6,BARREL_7,BARREL_8,BARREL_9)
    VALUES (DATEADD(second,CASE WHEN @i=25 THEN 24 ELSE @i END,@BaseTime),
        @i,@i+1,@i+2,@i+3,@i+4,@i+5,@i+6,@i+7,@i+8);
    SET @i += 1;
END;
SELECT COUNT(*) AS ExpectedRows, MIN(RowId) AS FirstKey, MAX(RowId) AS LastKey,
       COUNT(DISTINCT LogTime) AS DistinctMachineTimestamps FROM dbo.PilotReadings;
