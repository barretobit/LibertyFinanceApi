-- 009: Requests table: who uses the API, and from where. One row per request.
-- Source: 'LibertyFinance' = our website (its Origin is in the setting Cors:AllowedOrigins),
--   'Other website' = another website, 'No website' = a program, a bot or an address opened by hand.
-- UserId is empty when nobody was signed in. It has no foreign key: deleting a user deletes their
--   requests too, which the API does itself.
-- Country, Region, City and Organization (the internet provider) are looked up from the network of
--   ClientAddress, and empty when it is not known.
-- Never holds request bodies, query strings or session keys: they can carry private data.
-- The API writes at most 10,000 rows a day and deletes them after 90 days (RequestStore).
-- Also an index for Logs, whose rows are now counted per day and deleted after 90 days (LogStore).
-- Safe to run more than once: it does nothing when they already exist.

IF OBJECT_ID(N'dbo.Requests', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Requests (
        Id            BIGINT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Requests PRIMARY KEY,
        CreatedAt     DATETIME2             NOT NULL,
        Source        VARCHAR(20)           NOT NULL CONSTRAINT CK_Requests_Source CHECK (Source IN ('LibertyFinance', 'Other website', 'No website')),
        Origin        NVARCHAR(200)         NULL,
        Method        VARCHAR(10)           NOT NULL,
        Path          NVARCHAR(400)         NOT NULL,
        StatusCode    INT                   NOT NULL,
        DurationMs    INT                   NOT NULL,
        UserId        INT                   NULL,
        ClientAddress VARCHAR(45)           NOT NULL,
        Country       NVARCHAR(100)         NULL,
        Region        NVARCHAR(100)         NULL,
        City          NVARCHAR(100)         NULL,
        Organization  NVARCHAR(200)         NULL,
        UserAgent     NVARCHAR(400)         NULL
    );
    CREATE INDEX IX_Requests_CreatedAt ON dbo.Requests (CreatedAt);
END

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Logs_IsMachine_CreatedAt')
    CREATE INDEX IX_Logs_IsMachine_CreatedAt ON dbo.Logs (IsMachine, CreatedAt);
