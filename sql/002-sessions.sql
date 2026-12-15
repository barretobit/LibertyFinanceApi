-- 002: Sessions table.
-- One row per signed-in device. The session key itself is never stored:
-- only its SHA-256 hash, so a copy of this table cannot be used to sign in.
-- Deleting a user deletes their sessions.
-- Safe to run more than once: it does nothing when the table already exists.

IF OBJECT_ID(N'dbo.Sessions', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Sessions (
        Id         INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Sessions PRIMARY KEY,
        UserId     INT                NOT NULL CONSTRAINT FK_Sessions_Users REFERENCES dbo.Users (Id) ON DELETE CASCADE,
        TokenHash  BINARY(32)         NOT NULL CONSTRAINT UQ_Sessions_TokenHash UNIQUE,
        CreatedAt  DATETIME2          NOT NULL CONSTRAINT DF_Sessions_CreatedAt DEFAULT SYSUTCDATETIME(),
        LastUsedAt DATETIME2          NOT NULL CONSTRAINT DF_Sessions_LastUsedAt DEFAULT SYSUTCDATETIME(),
        ExpiresAt  DATETIME2          NOT NULL
    );

    CREATE INDEX IX_Sessions_UserId ON dbo.Sessions (UserId);
END
