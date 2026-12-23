-- 005: Logs table: errors the API met.
-- IsMachine: 1 = system error (a bug: an exception, a 5xx); 0 = a user's wrong action (a 4xx).
-- StatusCode, Method and Path are empty for an error logged outside a request.
-- UserId has no foreign key: deleting a user deletes their logs too, which the API does itself.
-- Never holds request bodies, query strings or headers: they can carry passwords and session keys.
-- Safe to run more than once: it does nothing when the table already exists.

IF OBJECT_ID(N'dbo.Logs', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Logs (
        Id         BIGINT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Logs PRIMARY KEY,
        CreatedAt  DATETIME2             NOT NULL,
        IsMachine  BIT                   NOT NULL,
        StatusCode INT                   NULL,
        Method     VARCHAR(10)           NULL,
        Path       NVARCHAR(400)         NULL,
        UserId     INT                   NULL,
        Message    NVARCHAR(4000)        NOT NULL,
        StackTrace NVARCHAR(MAX)         NULL
    );
END
