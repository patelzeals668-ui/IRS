-- Synthetic BDC-style sample database for development and tests.
-- AuditLog matches the real CHTQ007 layout. AlarmServer, BatchHeader_xx, Demo_Recipe and Users
-- are approximations until the real schema export is available.
-- Usage: sqlcmd -S localhost -U sa -P <pwd> -v DbName=CHTQ007 -i seed-sample-db.sql
IF DB_ID('$(DbName)') IS NOT NULL
BEGIN
    ALTER DATABASE [$(DbName)] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
    DROP DATABASE [$(DbName)];
END
GO
CREATE DATABASE [$(DbName)];
GO
USE [$(DbName)];
GO
CREATE TABLE dbo.AuditLog (
    [Message] nvarchar(255) NULL,
    [Description] nvarchar(1000) NULL,
    [ValueBefore] nvarchar(255) NULL,
    [ValueAfter] nvarchar(255) NULL,
    [TimeStamp] datetime NULL,
    [UserName] nvarchar(100) NULL,
    [Id] int IDENTITY(1,1) NOT NULL PRIMARY KEY
);
CREATE TABLE dbo.AlarmServer (
    [Id] int IDENTITY(1,1) NOT NULL PRIMARY KEY,
    [Text] nvarchar(500) NULL,
    [AlarmGroup] nvarchar(100) NULL,
    [Priority] int NULL,
    [ActiveTime] datetime NULL,
    [InactiveTime] datetime NULL,
    [AcknowledgeTime] datetime NULL,
    [AcknowledgedBy] nvarchar(100) NULL,
    [State] nvarchar(50) NULL,
    [Count] int NULL
);
CREATE TABLE dbo.BatchHeader_00 (
    [Id] int IDENTITY(1,1) NOT NULL PRIMARY KEY,
    [TimeStamp] datetime NOT NULL,
    [BatchNo] nvarchar(50) NULL,
    [Temperature] real NULL,
    [Pressure] real NULL,
    [Speed] int NULL,
    [Operator] nvarchar(100) NULL
);
CREATE TABLE dbo.BatchHeader_01 (
    [Id] int IDENTITY(1,1) NOT NULL PRIMARY KEY,
    [TimeStamp] datetime NOT NULL,
    [BatchNo] nvarchar(50) NULL,
    [Weight] real NULL,
    [Humidity] real NULL,
    [Operator] nvarchar(100) NULL
);
CREATE TABLE dbo.Demo_Recipe (
    [Id] int IDENTITY(1,1) NOT NULL PRIMARY KEY,
    [RecipeName] nvarchar(100) NOT NULL,
    [SetTemperature] real NULL,
    [SetPressure] real NULL,
    [MixTimeSec] int NULL
);
CREATE TABLE dbo.Users (
    [Id] int IDENTITY(1,1) NOT NULL PRIMARY KEY,
    [UserName] nvarchar(100) NOT NULL,
    [UserGroup] nvarchar(50) NULL,
    [Description] nvarchar(255) NULL
);
GO
SET NOCOUNT ON;
INSERT dbo.Users (UserName, UserGroup, Description) VALUES
 ('Administrator','Administrators','Built-in admin'),('Admin','Admins',NULL),('Supervisor','Supervisors',NULL),
 ('Manager','Managers',NULL),('Operator','Operators',NULL);
INSERT dbo.Demo_Recipe (RecipeName, SetTemperature, SetPressure, MixTimeSec) VALUES
 ('Recipe A', 65.0, 2.1, 300),('Recipe B', 72.5, 2.4, 420),('Recipe C', 58.0, 1.9, 240);

DECLARE @start datetime = '2023-11-11T15:48:43.403';
INSERT dbo.AuditLog ([Message],[Description],[ValueBefore],[ValueAfter],[TimeStamp],[UserName]) VALUES
 (NULL,'Administrator Logged in Successfully',NULL,NULL,@start,'Administrator'),
 ('3','Wrong Attempts 3 is Updated by the Administrator',NULL,'3',DATEADD(second,24,@start),'Administrator'),
 ('8','Password Length 8 is Updated by the Administrator',NULL,'8',DATEADD(second,31,@start),'Administrator'),
 ('9','Password Length 9 is Updated by the Administrator','8','9',DATEADD(second,35,@start),'Administrator'),
 (NULL,'Admin is Added by Administrator',NULL,NULL,DATEADD(second,81,@start),'Administrator'),
 (NULL,'Supervisor is Added by Administrator',NULL,NULL,DATEADD(second,124,@start),'Administrator'),
 (NULL,'Manager is Added by Administrator',NULL,NULL,DATEADD(second,155,@start),'Administrator'),
 (NULL,'Operator is Added by Administrator',NULL,NULL,DATEADD(second,171,@start),'Administrator'),
 ('Current User','Logout','Administrator','<no user>',DATEADD(second,195,@start),'<no user>'),
 (NULL,'Administrator Logged Out Successfully',NULL,NULL,DATEADD(second,196,@start),'<no user>');

DECLARE @i int = 0, @t datetime, @u nvarchar(50);
DECLARE @users TABLE (n int, u nvarchar(50));
INSERT @users VALUES (0,'Operator'),(1,'Supervisor'),(2,'Manager'),(3,'Admin');
WHILE @i < 3000
BEGIN
    SET @t = DATEADD(minute, @i * 7, '2023-11-12T06:00:00');
    SET @u = (SELECT u FROM @users WHERE n = @i % 4);
    IF @i % 5 = 0
        INSERT dbo.AuditLog ([Message],[Description],[ValueBefore],[ValueAfter],[TimeStamp],[UserName])
        VALUES ('SetTemperature', CONCAT('SetTemperature changed by ', @u), CAST(60 + @i % 10 AS nvarchar), CAST(61 + @i % 10 AS nvarchar), @t, @u);
    ELSE IF @i % 5 = 1
        INSERT dbo.AuditLog ([Message],[Description],[ValueBefore],[ValueAfter],[TimeStamp],[UserName])
        VALUES (NULL, CONCAT(@u, ' Logged in Successfully'), NULL, NULL, @t, @u);
    ELSE IF @i % 5 = 2
        INSERT dbo.AuditLog ([Message],[Description],[ValueBefore],[ValueAfter],[TimeStamp],[UserName])
        VALUES ('Recipe', CONCAT('Recipe ', CHAR(65 + @i % 3), ' loaded by ', @u), NULL, CONCAT('Recipe ', CHAR(65 + @i % 3)), @t, @u);

    INSERT dbo.BatchHeader_00 ([TimeStamp],[BatchNo],[Temperature],[Pressure],[Speed],[Operator])
    VALUES (@t, CONCAT('B-', 1000 + @i / 50), 60 + (@i % 17) * 0.5, 2 + (@i % 9) * 0.05, 1200 + @i % 300, @u);
    IF @i % 2 = 0
        INSERT dbo.BatchHeader_01 ([TimeStamp],[BatchNo],[Weight],[Humidity],[Operator])
        VALUES (@t, CONCAT('B-', 1000 + @i / 50), 25 + (@i % 11) * 0.1, 40 + @i % 15, @u);
    IF @i % 9 = 0
        INSERT dbo.AlarmServer ([Text],[AlarmGroup],[Priority],[ActiveTime],[InactiveTime],[AcknowledgeTime],[AcknowledgedBy],[State],[Count])
        VALUES (CHOOSE(@i % 4 + 1,'High temperature','Low pressure','Motor overload','Door open'),
                CHOOSE(@i % 3 + 1,'Process','Utilities','Safety'), @i % 3 + 1, @t,
                CASE WHEN @i % 27 = 0 THEN NULL ELSE DATEADD(minute, 3 + @i % 20, @t) END,
                CASE WHEN @i % 18 = 0 THEN NULL ELSE DATEADD(minute, 1 + @i % 5, @t) END,
                CASE WHEN @i % 18 = 0 THEN NULL ELSE @u END,
                CASE WHEN @i % 27 = 0 THEN 'Active' ELSE 'Normal' END, 1);
    SET @i += 1;
END
GO
