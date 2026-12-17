-- 003: The API sets every CreatedAt / UpdatedAt / LastUsedAt; the database fills in no time.
-- Removes the time defaults of Users and Sessions, and adds Users.UpdatedAt.
-- Safe to run more than once.

IF OBJECT_ID(N'dbo.DF_Users_CreatedAt', N'D') IS NOT NULL
    ALTER TABLE dbo.Users DROP CONSTRAINT DF_Users_CreatedAt;

IF OBJECT_ID(N'dbo.DF_Sessions_CreatedAt', N'D') IS NOT NULL
    ALTER TABLE dbo.Sessions DROP CONSTRAINT DF_Sessions_CreatedAt;

IF OBJECT_ID(N'dbo.DF_Sessions_LastUsedAt', N'D') IS NOT NULL
    ALTER TABLE dbo.Sessions DROP CONSTRAINT DF_Sessions_LastUsedAt;

-- Existing users get UpdatedAt = CreatedAt. The default only fills the existing rows and is
-- dropped at once; the UPDATE runs through EXEC because the column does not exist yet when
-- this batch is compiled.
IF COL_LENGTH(N'dbo.Users', N'UpdatedAt') IS NULL
BEGIN
    ALTER TABLE dbo.Users ADD UpdatedAt DATETIME2 NOT NULL CONSTRAINT DF_Users_UpdatedAt DEFAULT SYSUTCDATETIME();
    ALTER TABLE dbo.Users DROP CONSTRAINT DF_Users_UpdatedAt;
    EXEC (N'UPDATE dbo.Users SET UpdatedAt = CreatedAt');
END
