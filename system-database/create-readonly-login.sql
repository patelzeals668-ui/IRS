-- Creates a read-only SQL login for PlantReport (Reports and Data Explorer).
-- Usage: sqlcmd -S <server> -U sa -P <pwd> -v LoginName=plantreport_reader LoginPassword="<strong-password>" DbName=CHTQ007 -i create-readonly-login.sql
-- Run once per database the login should be able to read (the login itself is only created the first time).
IF SUSER_ID('$(LoginName)') IS NULL
    CREATE LOGIN [$(LoginName)] WITH PASSWORD = '$(LoginPassword)', CHECK_POLICY = ON, DEFAULT_DATABASE = [master];
GO
USE [$(DbName)];
GO
IF USER_ID('$(LoginName)') IS NULL
    CREATE USER [$(LoginName)] FOR LOGIN [$(LoginName)];
ALTER ROLE db_datareader ADD MEMBER [$(LoginName)];
ALTER ROLE db_denydatawriter ADD MEMBER [$(LoginName)];
GO
