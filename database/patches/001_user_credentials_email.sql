-- ====================================================================
-- VoyageHub Patch 001: Add User Credential Email & Temp Password Columns
-- Idempotent, additive patch for live SQL Server / Azure SQL databases.
-- No drops, no data loss. Existing users receive MustChangePassword = 0.
-- ====================================================================

IF COL_LENGTH('dbo.USERS', 'MustChangePassword') IS NULL
BEGIN
    ALTER TABLE dbo.USERS
        ADD MustChangePassword BIT NOT NULL
        CONSTRAINT DF_USERS_MustChangePassword DEFAULT 0;
END
GO

IF COL_LENGTH('dbo.USERS', 'TempPasswordExpiresAt') IS NULL
BEGIN
    ALTER TABLE dbo.USERS
        ADD TempPasswordExpiresAt DATETIME2 NULL;
END
GO

IF COL_LENGTH('dbo.USERS', 'CredentialsEmailStatus') IS NULL
BEGIN
    ALTER TABLE dbo.USERS
        ADD CredentialsEmailStatus NVARCHAR(20) NOT NULL
        CONSTRAINT DF_USERS_CredentialsEmailStatus DEFAULT 'NotSent';
END
GO

IF COL_LENGTH('dbo.USERS', 'CredentialsEmailSentAt') IS NULL
BEGIN
    ALTER TABLE dbo.USERS
        ADD CredentialsEmailSentAt DATETIME2 NULL;
END
GO
