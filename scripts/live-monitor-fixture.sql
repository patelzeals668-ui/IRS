-- Test only. Run on an isolated disposable SQL Server instance in a dedicated
-- database named PlantReportMonitorFixture. No existing objects are replaced.
IF DB_NAME() <> N'PlantReportMonitorFixture'
    THROW 51000, 'Use only the isolated PlantReportMonitorFixture database.', 1;
IF OBJECT_ID(N'dbo.Machine_1_Data') IS NOT NULL
    THROW 51001, 'Fixture already exists. Use a fresh test database.', 1;
CREATE TABLE dbo.Machine_1_Data (
    LogTime datetime NOT NULL,
    BARREL_1 float, BARREL_2 float, BARREL_3 float, BARREL_4 float, BARREL_5 float,
    BARREL_6 float, BARREL_7 float, BARREL_8 float, BARREL_9 float, BARREL_10 float
);
CREATE INDEX IX_Fixture_Time ON dbo.Machine_1_Data(LogTime DESC);
WITH samples AS (
    SELECT 1 AS n UNION ALL SELECT n+1 FROM samples WHERE n < 53
)
INSERT dbo.Machine_1_Data
SELECT DATEADD(second, (n-1)/3, CONVERT(datetime,'20260101',112)),
       n,n+1,n+2,n+3,n+4,n+5,n+6,n+7,n+8,n+9 FROM samples;
-- Expect 53 rows, 18 timestamp groups, and the keyless warning.
SELECT COUNT(*) AS Samples, COUNT(DISTINCT LogTime) AS Timestamps FROM dbo.Machine_1_Data;
