-- 010: How each user likes Max: one style for their account, another one for the game.
-- Safe to run more than once: each table is created only when it does not exist yet.
--
--   dbo.Users ─┬─ dbo.Styles    the account: the look, how numbers are written, the cards of the dashboard
--              └─ game.Styles   the game: the same choices without the dashboard, picked apart from the account
--
-- Two tables, as the game shares nothing with the rest but the user (see 008-game.sql).
-- A user without a row never picked anything. Deleting a user deletes both.
--
-- Choices holds one JSON object that the website reads and writes whole. It knows which choices there
-- are, and ignores those it does not know: a new choice needs no change here.
-- dbo.Users.Preferences is something else: the choices of the old website.
-- No defaults: the API writes every column, times included.
-- One batch (no GO): the tests run this file in a single command.

IF OBJECT_ID(N'dbo.Styles', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Styles (
        UserId    INT            NOT NULL CONSTRAINT PK_Styles PRIMARY KEY CONSTRAINT FK_Styles_Users REFERENCES dbo.Users (Id) ON DELETE CASCADE,
        Choices   NVARCHAR(4000) NOT NULL CONSTRAINT CK_Styles_Choices CHECK (ISJSON(Choices) = 1),
        CreatedAt DATETIME2      NOT NULL,
        UpdatedAt DATETIME2      NOT NULL
    );
END

IF OBJECT_ID(N'game.Styles', N'U') IS NULL
BEGIN
    CREATE TABLE game.Styles (
        UserId    INT            NOT NULL CONSTRAINT PK_Styles PRIMARY KEY CONSTRAINT FK_Styles_Users REFERENCES dbo.Users (Id) ON DELETE CASCADE,
        Choices   NVARCHAR(4000) NOT NULL CONSTRAINT CK_Styles_Choices CHECK (ISJSON(Choices) = 1),
        CreatedAt DATETIME2      NOT NULL,
        UpdatedAt DATETIME2      NOT NULL
    );
END
