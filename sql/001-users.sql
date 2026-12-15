-- 001: Users table.
-- Safe to run more than once: it does nothing when the table already exists.
-- Email and Username are unique. The default SQL Server collation ignores case,
-- so "Joao" and "joao" count as the same username.

IF OBJECT_ID(N'dbo.Users', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Users (
        Id               INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Users PRIMARY KEY,
        Name             NVARCHAR(100)      NOT NULL,
        Email            NVARCHAR(254)      NOT NULL CONSTRAINT UQ_Users_Email UNIQUE,
        Username         NVARCHAR(32)       NOT NULL CONSTRAINT UQ_Users_Username UNIQUE,
        PasswordHash     NVARCHAR(255)      NOT NULL,
        CreatedAt        DATETIME2          NOT NULL CONSTRAINT DF_Users_CreatedAt DEFAULT SYSUTCDATETIME(),
        LastLoginAt      DATETIME2          NULL,
        FailedLoginCount INT                NOT NULL CONSTRAINT DF_Users_FailedLoginCount DEFAULT 0,
        LockedUntil      DATETIME2          NULL
    );
END
