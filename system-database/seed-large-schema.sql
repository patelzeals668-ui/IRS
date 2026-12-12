-- Large-schema fixture for Data Explorer QA (acceptance test 4): 55 databases, one table with 120 columns
-- and 50,000 rows, and a table with 1,000,000 rows.
-- Usage: sqlcmd -S localhost -U sa -P <pwd> -i seed-large-schema.sql
SET NOCOUNT ON;
DECLARE @i int = 1, @name sysname, @sql nvarchar(max);
WHILE @i <= 55
BEGIN
    SET @name = CONCAT('QA_Plant_', RIGHT(CONCAT('00', @i), 2));
    IF DB_ID(@name) IS NULL
    BEGIN
        SET @sql = N'CREATE DATABASE ' + QUOTENAME(@name);
        EXEC (@sql);
        SET @sql = N'USE ' + QUOTENAME(@name) + N'; CREATE TABLE dbo.Readings (Id int IDENTITY PRIMARY KEY, TakenAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME(), Sensor nvarchar(50) NOT NULL, Value float NULL);
            INSERT dbo.Readings (Sensor, Value) SELECT TOP (200) CONCAT(''S'', ABS(CHECKSUM(NEWID())) % 20), RAND(CHECKSUM(NEWID())) * 100 FROM sys.all_objects;';
        EXEC (@sql);
    END
    SET @i += 1;
END
GO
USE [QA_Plant_01];
GO
IF OBJECT_ID('dbo.WideMeasurements') IS NULL
BEGIN
    DECLARE @cols nvarchar(max) = N'', @c int = 1;
    WHILE @c <= 120
    BEGIN
        SET @cols += CASE @c % 4
            WHEN 0 THEN CONCAT(N', [Tag_', RIGHT(CONCAT('00', @c), 3), N'] float NULL')
            WHEN 1 THEN CONCAT(N', [Label_', RIGHT(CONCAT('00', @c), 3), N'] nvarchar(40) NULL')
            WHEN 2 THEN CONCAT(N', [Count_', RIGHT(CONCAT('00', @c), 3), N'] int NULL')
            ELSE CONCAT(N', [Stamp_', RIGHT(CONCAT('00', @c), 3), N'] datetime2 NULL') END;
        SET @c += 1;
    END
    DECLARE @create nvarchar(max) = N'CREATE TABLE dbo.WideMeasurements (Id int IDENTITY PRIMARY KEY' + @cols + N');';
    EXEC (@create);
    INSERT dbo.WideMeasurements ([Label_001], [Count_002], [Stamp_003], [Tag_004])
    SELECT TOP (50000) CONCAT('Batch ', ROW_NUMBER() OVER (ORDER BY (SELECT NULL))), ABS(CHECKSUM(NEWID())) % 1000,
           DATEADD(SECOND, -ABS(CHECKSUM(NEWID())) % 864000, SYSUTCDATETIME()), RAND(CHECKSUM(NEWID())) * 100
    FROM sys.all_objects a CROSS JOIN sys.all_objects b;
END
IF OBJECT_ID('dbo.BigLog') IS NULL
BEGIN
    CREATE TABLE dbo.BigLog (Id bigint IDENTITY PRIMARY KEY, LoggedAt datetime2 NOT NULL, Level varchar(10) NOT NULL, Message nvarchar(200) NOT NULL);
    INSERT dbo.BigLog (LoggedAt, Level, Message)
    SELECT DATEADD(SECOND, -n, SYSUTCDATETIME()), CASE n % 3 WHEN 0 THEN 'INFO' WHEN 1 THEN 'WARN' ELSE 'ERROR' END, CONCAT('Event ', n)
    FROM (SELECT TOP (1000000) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n FROM sys.all_objects a CROSS JOIN sys.all_objects b) x;
END
GO
