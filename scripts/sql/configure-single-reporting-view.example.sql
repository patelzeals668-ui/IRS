-- TEMPLATE ONLY. Run as an authorized DBA after reviewing placeholders.
-- SQL Server login or approved Windows principal must already exist.
-- Do not use sysadmin, database owners, shared application logins, or db_datareader.
-- Create a reviewed VIEW exposing only non-secret fields before applying this script.
USE [ReplaceWithReportingDatabase];
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF OBJECT_ID(N'[reporting].[ApprovedMachineReadings]', N'V') IS NULL
    THROW 50000, 'Prepare and review the reporting view before granting any access.', 1;
IF SUSER_ID(N'ReplaceWithDedicatedPlantReportLogin') IS NULL
    THROW 50001, 'The dedicated SQL Server login has not been created.', 1;
IF DATABASE_PRINCIPAL_ID(N'PlantReportReader') IS NOT NULL
    THROW 50002, 'Existing database user: review permissions before proceeding.', 1;
CREATE USER [PlantReportReader] FOR LOGIN [ReplaceWithDedicatedPlantReportLogin];
GRANT SELECT ON OBJECT::[reporting].[ApprovedMachineReadings] TO [PlantReportReader];
COMMIT TRANSACTION;
GO
-- Verify as the dedicated login (not as DBA): approved SELECT succeeds;
-- SELECT on base, authentication and unapproved tables fails. Review group grants,
-- server/database roles, ownership and VIEW ANY DATABASE separately.
