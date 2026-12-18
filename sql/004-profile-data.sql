-- 004: Profile data: everything a Liberty Finance profile holds.
-- Safe to run more than once: each table is created only when it does not exist yet.
--
--   Users ── Profiles ─┬─ Custodians
--                      ├─ Portfolios ── Accounts ─┬─ Transactions
--                      │                          └─ Assets ── AssetHistory
--                      ├─ Incomes
--                      ├─ Expenses
--                      ├─ Debts
--                      └─ Goals ── GoalAllocations ──> Accounts
--
-- Only facts are stored; balances, holdings and similar values are computed by the app.
-- No defaults: the API writes every column, times included.
--
-- Deleting a user deletes all their data; deleting a portfolio deletes its accounts with
-- everything in them. SQL Server allows one cascading path per table, so two references
-- do not cascade and the API clears them first:
--   - Accounts.CustodianId: set to NULL before deleting a custodian.
--   - GoalAllocations.GoalId: deleted before deleting the goal.
--
-- Money is DECIMAL(19, 4); grams, shares and unit prices DECIMAL(19, 6); percentages DECIMAL(9, 4).
-- One batch (no GO): the tests run this file in a single command.

-- UI choices that follow the user: accent color, corner radius, Wall Street currency and metal unit.
IF COL_LENGTH(N'dbo.Users', N'Preferences') IS NULL
    ALTER TABLE dbo.Users ADD
        Preferences NVARCHAR(MAX) NULL CONSTRAINT CK_Users_Preferences CHECK (ISJSON(Preferences) = 1);

IF OBJECT_ID(N'dbo.Profiles', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Profiles (
        Id           INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Profiles PRIMARY KEY,
        UserId       INT                NOT NULL CONSTRAINT FK_Profiles_Users REFERENCES dbo.Users (Id) ON DELETE CASCADE,
        Name         NVARCHAR(100)      NOT NULL CONSTRAINT CK_Profiles_Name CHECK (LEN(Name) > 0),
        MainCurrency CHAR(3)            NOT NULL CONSTRAINT CK_Profiles_MainCurrency CHECK (MainCurrency LIKE '[A-Z][A-Z][A-Z]'),
        CreatedAt    DATETIME2          NOT NULL,
        UpdatedAt    DATETIME2          NOT NULL,
        CONSTRAINT UQ_Profiles_UserId_Name UNIQUE (UserId, Name)
    );
END

IF OBJECT_ID(N'dbo.Custodians', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Custodians (
        Id        INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Custodians PRIMARY KEY,
        ProfileId INT                NOT NULL CONSTRAINT FK_Custodians_Profiles REFERENCES dbo.Profiles (Id) ON DELETE CASCADE,
        Name      NVARCHAR(100)      NOT NULL CONSTRAINT CK_Custodians_Name CHECK (LEN(Name) > 0),
        Notes     NVARCHAR(1000)     NOT NULL,
        CreatedAt DATETIME2          NOT NULL,
        UpdatedAt DATETIME2          NOT NULL
    );
    CREATE INDEX IX_Custodians_ProfileId ON dbo.Custodians (ProfileId);
END

IF OBJECT_ID(N'dbo.Portfolios', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Portfolios (
        Id          INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Portfolios PRIMARY KEY,
        ProfileId   INT                NOT NULL CONSTRAINT FK_Portfolios_Profiles REFERENCES dbo.Profiles (Id) ON DELETE CASCADE,
        Name        NVARCHAR(100)      NOT NULL CONSTRAINT CK_Portfolios_Name CHECK (LEN(Name) > 0),
        Description NVARCHAR(500)      NOT NULL,
        CreatedAt   DATETIME2          NOT NULL,
        UpdatedAt   DATETIME2          NOT NULL
    );
    CREATE INDEX IX_Portfolios_ProfileId ON dbo.Portfolios (ProfileId);
END

-- Type uses the app's names. MetalType is set on Precious Metal accounts only.
-- Opening*: where the app starts tracking the account. OpeningValue is what it already held
-- on OpeningDate: never counted as money put in, nor as a gain. OpeningCostBasis is the part
-- of it that was the user's own money (NULL = all of it). OpeningQuantity: metal grams held then.
-- DisabledOn: NULL = active; a disabled account is hidden but keeps its history.
IF OBJECT_ID(N'dbo.Accounts', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Accounts (
        Id                      INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Accounts PRIMARY KEY,
        PortfolioId             INT                NOT NULL CONSTRAINT FK_Accounts_Portfolios REFERENCES dbo.Portfolios (Id) ON DELETE CASCADE,
        CustodianId             INT                NULL     CONSTRAINT FK_Accounts_Custodians REFERENCES dbo.Custodians (Id),
        Name                    NVARCHAR(100)      NOT NULL CONSTRAINT CK_Accounts_Name CHECK (LEN(Name) > 0),
        Type                    VARCHAR(20)        NOT NULL CONSTRAINT CK_Accounts_Type CHECK (Type IN
                                    ('Cash Account', 'Investment Account', 'Retirement Fund', 'Tangible Asset', 'Real Estate', 'Precious Metal')),
        Currency                CHAR(3)            NOT NULL CONSTRAINT CK_Accounts_Currency CHECK (Currency LIKE '[A-Z][A-Z][A-Z]'),
        MetalType               VARCHAR(10)        NULL     CONSTRAINT CK_Accounts_MetalType CHECK (MetalType IN ('Gold', 'Silver', 'Platinum', 'Palladium')),
        OpeningDate             DATE               NOT NULL,
        OpeningValue            DECIMAL(19, 4)     NOT NULL CONSTRAINT CK_Accounts_OpeningValue CHECK (OpeningValue >= 0),
        OpeningCostBasis        DECIMAL(19, 4)     NULL     CONSTRAINT CK_Accounts_OpeningCostBasis CHECK (OpeningCostBasis >= 0),
        OpeningQuantity         DECIMAL(19, 6)     NULL     CONSTRAINT CK_Accounts_OpeningQuantity CHECK (OpeningQuantity >= 0),
        TrackPerformance        BIT                NOT NULL,
        ValueOnly               BIT                NOT NULL,
        IncludeInNetWorth       BIT                NOT NULL,
        IncludeInLiquidNetWorth BIT                NOT NULL,
        Notes                   NVARCHAR(1000)     NOT NULL,
        DisabledOn              DATE               NULL,
        CreatedAt               DATETIME2          NOT NULL,
        UpdatedAt               DATETIME2          NOT NULL,
        CONSTRAINT CK_Accounts_MetalOnlyForMetal CHECK (
            (Type = 'Precious Metal' AND MetalType IS NOT NULL) OR (Type <> 'Precious Metal' AND MetalType IS NULL))
    );
    CREATE INDEX IX_Accounts_PortfolioId ON dbo.Accounts (PortfolioId);
    CREATE INDEX IX_Accounts_CustodianId ON dbo.Accounts (CustodianId);
END

-- Amount is signed: withdrawals and sells are negative; a fee is included in it.
-- Buy and sell are metal trades (no Symbol) or stock and ETF trades (Symbol = Randata symbol).
-- Quantity is grams or shares; UnitPrice is per gram or per share, in the account's currency.
IF OBJECT_ID(N'dbo.Transactions', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Transactions (
        Id        INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Transactions PRIMARY KEY,
        AccountId INT                NOT NULL CONSTRAINT FK_Transactions_Accounts REFERENCES dbo.Accounts (Id) ON DELETE CASCADE,
        Type      VARCHAR(10)        NOT NULL CONSTRAINT CK_Transactions_Type CHECK (Type IN ('deposit', 'withdrawal', 'valuation', 'buy', 'sell')),
        Date      DATE               NOT NULL,
        Amount    DECIMAL(19, 4)     NOT NULL,
        Symbol    VARCHAR(32)        NULL,
        Quantity  DECIMAL(19, 6)     NULL,
        UnitPrice DECIMAL(19, 6)     NULL,
        Fee       DECIMAL(19, 4)     NULL     CONSTRAINT CK_Transactions_Fee CHECK (Fee >= 0),
        Notes     NVARCHAR(500)      NOT NULL,
        CreatedAt DATETIME2          NOT NULL,
        UpdatedAt DATETIME2          NOT NULL,
        -- IS NOT NULL is spelled out: a CHECK on NULL counts as passed.
        CONSTRAINT CK_Transactions_Trade CHECK (
            Type NOT IN ('buy', 'sell') OR (Quantity IS NOT NULL AND UnitPrice IS NOT NULL AND Quantity > 0 AND UnitPrice > 0)),
        CONSTRAINT CK_Transactions_SymbolOnTrades CHECK (Symbol IS NULL OR Type IN ('buy', 'sell'))
    );
    CREATE INDEX IX_Transactions_AccountId_Date ON dbo.Transactions (AccountId, Date);
END

-- Items of Tangible Asset and Real Estate accounts. Sold when SaleDate and SaleValue are set.
IF OBJECT_ID(N'dbo.Assets', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Assets (
        Id                  INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Assets PRIMARY KEY,
        AccountId           INT                NOT NULL CONSTRAINT FK_Assets_Accounts REFERENCES dbo.Accounts (Id) ON DELETE CASCADE,
        Name                NVARCHAR(100)      NOT NULL CONSTRAINT CK_Assets_Name CHECK (LEN(Name) > 0),
        Currency            CHAR(3)            NOT NULL CONSTRAINT CK_Assets_Currency CHECK (Currency LIKE '[A-Z][A-Z][A-Z]'),
        PurchaseDate        DATE               NOT NULL,
        PurchaseValue       DECIMAL(19, 4)     NOT NULL CONSTRAINT CK_Assets_PurchaseValue CHECK (PurchaseValue > 0),
        MortgageAtPurchase  DECIMAL(19, 4)     NULL     CONSTRAINT CK_Assets_MortgageAtPurchase CHECK (MortgageAtPurchase >= 0),
        DepreciationPercent DECIMAL(9, 4)      NOT NULL CONSTRAINT CK_Assets_DepreciationPercent CHECK (DepreciationPercent BETWEEN -100 AND 100),
        OwnershipPercent    DECIMAL(9, 4)      NOT NULL CONSTRAINT CK_Assets_OwnershipPercent CHECK (OwnershipPercent BETWEEN 0 AND 100),
        SaleDate            DATE               NULL,
        SaleValue           DECIMAL(19, 4)     NULL     CONSTRAINT CK_Assets_SaleValue CHECK (SaleValue >= 0),
        CreatedAt           DATETIME2          NOT NULL,
        UpdatedAt           DATETIME2          NOT NULL,
        CONSTRAINT CK_Assets_Sale CHECK ((SaleDate IS NULL AND SaleValue IS NULL) OR (SaleDate IS NOT NULL AND SaleValue IS NOT NULL))
    );
    CREATE INDEX IX_Assets_AccountId ON dbo.Assets (AccountId);
END

-- Dated values of an asset, each applying from its date on:
-- 'value' = full market value (100%, before the mortgage), 'mortgage' = full mortgage still owed.
IF OBJECT_ID(N'dbo.AssetHistory', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AssetHistory (
        Id        INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_AssetHistory PRIMARY KEY,
        AssetId   INT                NOT NULL CONSTRAINT FK_AssetHistory_Assets REFERENCES dbo.Assets (Id) ON DELETE CASCADE,
        Kind      VARCHAR(10)        NOT NULL CONSTRAINT CK_AssetHistory_Kind CHECK (Kind IN ('value', 'mortgage')),
        Date      DATE               NOT NULL,
        Amount    DECIMAL(19, 4)     NOT NULL CONSTRAINT CK_AssetHistory_Amount CHECK (Amount >= 0),
        CreatedAt DATETIME2          NOT NULL,
        UpdatedAt DATETIME2          NOT NULL,
        CONSTRAINT UQ_AssetHistory_AssetId_Kind_Date UNIQUE (AssetId, Kind, Date)
    );
END

-- Month is 'YYYY-MM'. Date is optional; when set, it falls in Month.
IF OBJECT_ID(N'dbo.Incomes', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Incomes (
        Id        INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Incomes PRIMARY KEY,
        ProfileId INT                NOT NULL CONSTRAINT FK_Incomes_Profiles REFERENCES dbo.Profiles (Id) ON DELETE CASCADE,
        Month     CHAR(7)            NOT NULL CONSTRAINT CK_Incomes_Month CHECK (Month LIKE '[1-2][0-9][0-9][0-9]-0[1-9]' OR Month LIKE '[1-2][0-9][0-9][0-9]-1[0-2]'),
        Date      DATE               NULL,
        Source    NVARCHAR(100)      NOT NULL CONSTRAINT CK_Incomes_Source CHECK (LEN(Source) > 0),
        Amount    DECIMAL(19, 4)     NOT NULL CONSTRAINT CK_Incomes_Amount CHECK (Amount > 0),
        Currency  CHAR(3)            NOT NULL CONSTRAINT CK_Incomes_Currency CHECK (Currency LIKE '[A-Z][A-Z][A-Z]'),
        Notes     NVARCHAR(1000)     NOT NULL,
        CreatedAt DATETIME2          NOT NULL,
        UpdatedAt DATETIME2          NOT NULL,
        CONSTRAINT CK_Incomes_DateInMonth CHECK (Date IS NULL OR CONVERT(CHAR(7), Date, 126) = Month)
    );
    CREATE INDEX IX_Incomes_ProfileId ON dbo.Incomes (ProfileId);
END

-- PaymentMonth (1 to 12) is for yearly expenses only. 006 adds one-off ('once') expenses.
IF OBJECT_ID(N'dbo.Expenses', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Expenses (
        Id           INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Expenses PRIMARY KEY,
        ProfileId    INT                NOT NULL CONSTRAINT FK_Expenses_Profiles REFERENCES dbo.Profiles (Id) ON DELETE CASCADE,
        Year         SMALLINT           NOT NULL CONSTRAINT CK_Expenses_Year CHECK (Year BETWEEN 1900 AND 2200),
        Description  NVARCHAR(200)      NOT NULL CONSTRAINT CK_Expenses_Description CHECK (LEN(Description) > 0),
        Amount       DECIMAL(19, 4)     NOT NULL CONSTRAINT CK_Expenses_Amount CHECK (Amount > 0),
        Currency     CHAR(3)            NOT NULL CONSTRAINT CK_Expenses_Currency CHECK (Currency LIKE '[A-Z][A-Z][A-Z]'),
        Frequency    VARCHAR(7)         NOT NULL CONSTRAINT CK_Expenses_Frequency CHECK (Frequency IN ('monthly', 'yearly')),
        PaymentMonth TINYINT            NULL     CONSTRAINT CK_Expenses_PaymentMonth CHECK (PaymentMonth BETWEEN 1 AND 12),
        Notes        NVARCHAR(1000)     NOT NULL,
        CreatedAt    DATETIME2          NOT NULL,
        UpdatedAt    DATETIME2          NOT NULL,
        CONSTRAINT CK_Expenses_PaymentMonthIfYearly CHECK (PaymentMonth IS NULL OR Frequency = 'yearly')
    );
    CREATE INDEX IX_Expenses_ProfileId ON dbo.Expenses (ProfileId);
END

-- Direction: 'owe' = I owe Person, 'owed' = Person owes me.
IF OBJECT_ID(N'dbo.Debts', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Debts (
        Id          INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Debts PRIMARY KEY,
        ProfileId   INT                NOT NULL CONSTRAINT FK_Debts_Profiles REFERENCES dbo.Profiles (Id) ON DELETE CASCADE,
        Description NVARCHAR(200)      NOT NULL CONSTRAINT CK_Debts_Description CHECK (LEN(Description) > 0),
        Person      NVARCHAR(100)      NOT NULL,
        Direction   VARCHAR(4)         NOT NULL CONSTRAINT CK_Debts_Direction CHECK (Direction IN ('owe', 'owed')),
        Amount      DECIMAL(19, 4)     NOT NULL CONSTRAINT CK_Debts_Amount CHECK (Amount > 0),
        Currency    CHAR(3)            NOT NULL CONSTRAINT CK_Debts_Currency CHECK (Currency LIKE '[A-Z][A-Z][A-Z]'),
        Date        DATE               NOT NULL,
        Notes       NVARCHAR(1000)     NOT NULL,
        CreatedAt   DATETIME2          NOT NULL,
        UpdatedAt   DATETIME2          NOT NULL
    );
    CREATE INDEX IX_Debts_ProfileId ON dbo.Debts (ProfileId);
END

-- Target is in the profile's main currency. Priority 1 is funded first.
IF OBJECT_ID(N'dbo.Goals', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Goals (
        Id        INT IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Goals PRIMARY KEY,
        ProfileId INT                NOT NULL CONSTRAINT FK_Goals_Profiles REFERENCES dbo.Profiles (Id) ON DELETE CASCADE,
        Name      NVARCHAR(100)      NOT NULL CONSTRAINT CK_Goals_Name CHECK (LEN(Name) > 0),
        Target    DECIMAL(19, 4)     NOT NULL CONSTRAINT CK_Goals_Target CHECK (Target > 0),
        Priority  INT                NOT NULL,
        CreatedAt DATETIME2          NOT NULL,
        UpdatedAt DATETIME2          NOT NULL
    );
    CREATE INDEX IX_Goals_ProfileId ON dbo.Goals (ProfileId);
END

-- The accounts funding a goal, saved together with the goal. Position 1 is drawn on first.
IF OBJECT_ID(N'dbo.GoalAllocations', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.GoalAllocations (
        GoalId       INT           NOT NULL CONSTRAINT FK_GoalAllocations_Goals REFERENCES dbo.Goals (Id),
        AccountId    INT           NOT NULL CONSTRAINT FK_GoalAllocations_Accounts REFERENCES dbo.Accounts (Id) ON DELETE CASCADE,
        SharePercent DECIMAL(9, 4) NOT NULL CONSTRAINT CK_GoalAllocations_SharePercent CHECK (SharePercent BETWEEN 0 AND 100),
        Position     INT           NOT NULL,
        CONSTRAINT PK_GoalAllocations PRIMARY KEY (GoalId, AccountId)
    );
    CREATE INDEX IX_GoalAllocations_AccountId ON dbo.GoalAllocations (AccountId);
END
