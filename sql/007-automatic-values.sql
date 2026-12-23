-- 007: Accounts.AutomaticValues: 1 = the account is worth what it holds times the market price,
-- so it takes buys and sells only, never a typed value.
--   - Precious Metal: always 1 (the API sees to it). It is worth its grams times the metal's price.
--   - Investment Account: 1 when the user keeps its shares in it: its shares times their price.
--     Values typed before that stay as its history (see Max's js/valuation.js).
--   - Every other type: 0.
-- The default lets an API version from before this script go on adding accounts.
-- Safe to run more than once. One batch (no GO): the tests run this file in a single command,
-- so what names the new column runs through EXEC (it does not exist yet when this is compiled).

IF COL_LENGTH(N'dbo.Accounts', N'AutomaticValues') IS NULL
BEGIN
    ALTER TABLE dbo.Accounts ADD AutomaticValues BIT NOT NULL CONSTRAINT DF_Accounts_AutomaticValues DEFAULT 0;
    EXEC (N'UPDATE dbo.Accounts SET AutomaticValues = 1 WHERE Type = ''Precious Metal''');
    EXEC (N'ALTER TABLE dbo.Accounts ADD CONSTRAINT CK_Accounts_AutomaticValues CHECK (AutomaticValues = 0 OR Type IN (''Investment Account'', ''Precious Metal''))');
END
