-- 008: The game (Vaulty), in a schema of its own.
-- Safe to run more than once: each table is created only when it does not exist yet.
--
--   dbo.Users ─┬─ game.Players
--              └─ game.Games ─┬─ game.Days
--                             └─ game.Activity
--
--   game.MarketDays, game.Symbols, game.Prices, game.Splits, game.Dividends: the market, the same for all players
--
-- The game shares nothing with the profiles, portfolios and accounts of the regular app: its only link
-- to the rest of the database is the user who plays. Deleting a user deletes their games.
--
-- game.Games.State holds the whole game as JSON; only the API writes it, after checking every rule.
-- Revision goes up with each write, so two requests at the same time never overwrite each other.
-- Prices are written once per day and never changed: everybody trades at the same ones.
-- No defaults: the API writes every column, times included.
-- One batch (no GO): the tests run this file in a single command.

IF SCHEMA_ID(N'game') IS NULL
    EXEC (N'CREATE SCHEMA game');

-- The public name on the scoreboard. Never the username.
IF OBJECT_ID(N'game.Players', N'U') IS NULL
BEGIN
    CREATE TABLE game.Players (
        UserId    INT          NOT NULL CONSTRAINT PK_Players PRIMARY KEY CONSTRAINT FK_Players_Users REFERENCES dbo.Users (Id) ON DELETE CASCADE,
        Nickname  NVARCHAR(20) NOT NULL CONSTRAINT UQ_Players_Nickname UNIQUE CONSTRAINT CK_Players_Nickname CHECK (LEN(Nickname) >= 3),
        CreatedAt DATETIME2    NOT NULL,
        UpdatedAt DATETIME2    NOT NULL
    );
END

IF OBJECT_ID(N'game.Games', N'U') IS NULL
BEGIN
    CREATE TABLE game.Games (
        Id        INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Games PRIMARY KEY,
        UserId    INT                NOT NULL CONSTRAINT FK_Games_Users REFERENCES dbo.Users (Id) ON DELETE CASCADE,
        City      VARCHAR(20)        NOT NULL,
        Level     VARCHAR(20)        NOT NULL,
        Currency  CHAR(3)            NOT NULL CONSTRAINT CK_Games_Currency CHECK (Currency LIKE '[A-Z][A-Z][A-Z]'),
        Status    VARCHAR(10)        NOT NULL CONSTRAINT CK_Games_Status CHECK (Status IN ('active', 'ended', 'bankrupt')),
        StartedOn DATE               NOT NULL,
        -- The last day the game has settled.
        LastDay   DATE               NOT NULL,
        State     NVARCHAR(MAX)      NOT NULL CONSTRAINT CK_Games_State CHECK (ISJSON(State) = 1),
        Revision  INT                NOT NULL,
        CreatedAt DATETIME2          NOT NULL,
        UpdatedAt DATETIME2          NOT NULL,
        -- 9999-12-31 while the game is running, which lets a user have one running game per level.
        EndedAt   DATETIME2          NOT NULL,
        CONSTRAINT UQ_Games_UserId_Level_EndedAt UNIQUE (UserId, Level, EndedAt)
    );
    CREATE INDEX IX_Games_Level_Status ON game.Games (Level, Status);
END

-- One row per game and settled day, for the chart and the scoreboard. Money in US dollars.
IF OBJECT_ID(N'game.Days', N'U') IS NULL
BEGIN
    CREATE TABLE game.Days (
        GameId      INT            NOT NULL CONSTRAINT FK_Days_Games REFERENCES game.Games (Id) ON DELETE CASCADE,
        Day         DATE           NOT NULL,
        NetWorth    DECIMAL(19, 2) NOT NULL,
        Invested    DECIMAL(19, 2) NOT NULL,
        Cash        DECIMAL(19, 2) NOT NULL,
        -- Starts at 1 and grows with the result of the investments, whatever is paid in or out.
        ReturnIndex DECIMAL(19, 8) NOT NULL,
        -- The net worth in years of living costs of the city.
        Freedom     DECIMAL(19, 4) NOT NULL,
        CONSTRAINT PK_Days PRIMARY KEY (GameId, Day)
    );
END

-- Everything that happened in a game. Rows are only ever added.
IF OBJECT_ID(N'game.Activity', N'U') IS NULL
BEGIN
    CREATE TABLE game.Activity (
        Id         BIGINT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Activity PRIMARY KEY,
        GameId     INT                   NOT NULL CONSTRAINT FK_Activity_Games REFERENCES game.Games (Id) ON DELETE CASCADE,
        Day        DATE                  NOT NULL,
        HappenedAt DATETIME2             NOT NULL,
        Kind       VARCHAR(20)           NOT NULL,
        Symbol     VARCHAR(20)           NULL,
        Text       NVARCHAR(300)         NOT NULL,
        Amount     DECIMAL(19, 2)        NULL,
        Currency   CHAR(3)               NULL
    );
    CREATE INDEX IX_Activity_GameId_Id ON game.Activity (GameId, Id);
END

-- The days whose closing prices are in.
IF OBJECT_ID(N'game.MarketDays', N'U') IS NULL
BEGIN
    CREATE TABLE game.MarketDays (
        Day      DATE      NOT NULL CONSTRAINT PK_MarketDays PRIMARY KEY,
        ClosedAt DATETIME2 NOT NULL
    );
END

IF OBJECT_ID(N'game.Symbols', N'U') IS NULL
BEGIN
    CREATE TABLE game.Symbols (
        Symbol    VARCHAR(20)   NOT NULL CONSTRAINT PK_Symbols PRIMARY KEY,
        Name      NVARCHAR(200) NOT NULL,
        Type      VARCHAR(10)   NOT NULL CONSTRAINT CK_Symbols_Type CHECK (Type IN ('stock', 'etf', 'crypto', 'metal', 'fx')),
        Currency  CHAR(3)       NOT NULL,
        UpdatedAt DATETIME2     NOT NULL
    );
END

-- As traded on that day: not adjusted for dividends. British shares in pounds, not pence.
IF OBJECT_ID(N'game.Prices', N'U') IS NULL
BEGIN
    CREATE TABLE game.Prices (
        Day        DATE           NOT NULL,
        Symbol     VARCHAR(20)    NOT NULL,
        OpenPrice  DECIMAL(19, 8) NOT NULL,
        HighPrice  DECIMAL(19, 8) NOT NULL,
        LowPrice   DECIMAL(19, 8) NOT NULL,
        ClosePrice DECIMAL(19, 8) NOT NULL CONSTRAINT CK_Prices_ClosePrice CHECK (ClosePrice > 0),
        CONSTRAINT PK_Prices PRIMARY KEY (Day, Symbol)
    );
    CREATE INDEX IX_Prices_Symbol_Day ON game.Prices (Symbol, Day) INCLUDE (ClosePrice);
END

-- Ratio: new shares for each old one, from this day on.
IF OBJECT_ID(N'game.Splits', N'U') IS NULL
BEGIN
    CREATE TABLE game.Splits (
        Symbol VARCHAR(20)    NOT NULL,
        Day    DATE           NOT NULL,
        Ratio  DECIMAL(19, 8) NOT NULL CONSTRAINT CK_Splits_Ratio CHECK (Ratio > 0),
        CONSTRAINT PK_Splits PRIMARY KEY (Symbol, Day)
    );
END

-- Per share, in the share's currency, for who held it before Day. PaidOn: the market day it was seen and paid.
IF OBJECT_ID(N'game.Dividends', N'U') IS NULL
BEGIN
    CREATE TABLE game.Dividends (
        Symbol VARCHAR(20)    NOT NULL,
        Day    DATE           NOT NULL,
        Amount DECIMAL(19, 8) NOT NULL CONSTRAINT CK_Dividends_Amount CHECK (Amount > 0),
        PaidOn DATE           NOT NULL,
        CONSTRAINT PK_Dividends PRIMARY KEY (Symbol, Day)
    );
    CREATE INDEX IX_Dividends_PaidOn ON game.Dividends (PaidOn);
END
