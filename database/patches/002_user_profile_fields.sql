-- ====================================================================
-- VoyageHub Patch 002: Add User Profile Directory Columns
-- Idempotent, additive patch for live SQL Server / Azure SQL databases.
-- No drops, no data loss.
-- ====================================================================

IF COL_LENGTH('dbo.USERS', 'EmployeeCode') IS NULL
BEGIN
    ALTER TABLE dbo.USERS
        ADD EmployeeCode NVARCHAR(50) NULL;
END
GO

IF COL_LENGTH('dbo.USERS', 'PhoneNumber') IS NULL
BEGIN
    ALTER TABLE dbo.USERS
        ADD PhoneNumber NVARCHAR(30) NULL;
END
GO

IF COL_LENGTH('dbo.USERS', 'HomeCity') IS NULL
BEGIN
    ALTER TABLE dbo.USERS
        ADD HomeCity NVARCHAR(100) NULL;
END
GO
