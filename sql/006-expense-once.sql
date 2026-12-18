-- 006: One-off expenses. Besides 'monthly' and 'yearly', an expense can be 'once': paid a single
-- time, in its PaymentMonth of its Year, and not part of the plan that repeats every year.
--   - monthly: PaymentMonth is NULL
--   - yearly:  PaymentMonth is its month, or NULL when it is spread over the year
--   - once:    PaymentMonth is required
-- Replaces CK_Expenses_PaymentMonthIfYearly with CK_Expenses_PaymentMonthByFrequency.
-- Safe to run more than once. One batch (no GO): the tests run this file in a single command.

IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_Expenses_Frequency' AND definition NOT LIKE N'%once%')
    ALTER TABLE dbo.Expenses DROP CONSTRAINT CK_Expenses_Frequency;

IF OBJECT_ID(N'dbo.CK_Expenses_Frequency', N'C') IS NULL
    ALTER TABLE dbo.Expenses ADD CONSTRAINT CK_Expenses_Frequency CHECK (Frequency IN ('monthly', 'yearly', 'once'));

IF OBJECT_ID(N'dbo.CK_Expenses_PaymentMonthIfYearly', N'C') IS NOT NULL
    ALTER TABLE dbo.Expenses DROP CONSTRAINT CK_Expenses_PaymentMonthIfYearly;

IF OBJECT_ID(N'dbo.CK_Expenses_PaymentMonthByFrequency', N'C') IS NULL
    ALTER TABLE dbo.Expenses ADD CONSTRAINT CK_Expenses_PaymentMonthByFrequency CHECK (
        (Frequency = 'monthly' AND PaymentMonth IS NULL)
        OR Frequency = 'yearly'
        OR (Frequency = 'once' AND PaymentMonth IS NOT NULL)
    );
