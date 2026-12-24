using System.Data;
using Dapper;
using LibertyFinanceGame.Engine;
using Microsoft.Data.SqlClient;

namespace LibertyFinanceGame.Data;

public sealed record PriceRow(DateTime Day, string Symbol, decimal OpenPrice, decimal HighPrice, decimal LowPrice, decimal ClosePrice);
public sealed record SymbolRow(string Symbol, string Name, string Type, string Currency);
public sealed record SplitRow(string Symbol, DateTime Day, decimal Ratio);
public sealed record DividendRow(string Symbol, DateTime Day, decimal Amount, DateTime PaidOn);

/// <summary>Everything stored about the market, read in one go.</summary>
public sealed record StoredMarket(
    IReadOnlyList<DateTime> Days, IReadOnlyList<SymbolRow> Symbols, IReadOnlyList<PriceRow> Prices, IReadOnlyList<SplitRow> Splits, IReadOnlyList<DividendRow> Dividends);

/// <summary>What new market days add. Days: from the oldest to the newest.</summary>
public sealed record MarketUpdate(
    IReadOnlyList<DateOnly> Days, IReadOnlyList<SymbolRow> Symbols, IReadOnlyList<PriceRow> Prices, IReadOnlyList<SplitRow> Splits, IReadOnlyList<DividendRow> Dividends);

/// <summary>The market tables: MarketDays, Symbols, Prices, Splits and Dividends.</summary>
public sealed class MarketStore(GameDatabase database, TimeProvider clock)
{
    public async Task<StoredMarket> ReadAsync(CancellationToken cancellation)
    {
        await using var connection = await database.OpenAsync(cancellation);
        await using var results = await connection.QueryMultipleAsync(new CommandDefinition(
            """
            SELECT Day FROM game.MarketDays ORDER BY Day;
            SELECT Symbol, Name, Type, Currency FROM game.Symbols;
            SELECT Day, Symbol, OpenPrice, HighPrice, LowPrice, ClosePrice FROM game.Prices ORDER BY Day;
            SELECT Symbol, Day, Ratio FROM game.Splits;
            SELECT Symbol, Day, Amount, PaidOn FROM game.Dividends;
            """, commandTimeout: 60, cancellationToken: cancellation));
        return new StoredMarket(
            (await results.ReadAsync<DateTime>()).ToList(), (await results.ReadAsync<SymbolRow>()).ToList(), (await results.ReadAsync<PriceRow>()).ToList(),
            (await results.ReadAsync<SplitRow>()).ToList(), (await results.ReadAsync<DividendRow>()).ToList());
    }

    /// <summary>Adds days, all or nothing. False when another process added one of them first: then nothing is written.</summary>
    public async Task<bool> AddAsync(MarketUpdate update, CancellationToken cancellation)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await using var connection = await database.OpenAsync(cancellation);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellation);
        // The lock makes a second updater wait here until the first one is done.
        var known = (await connection.QueryAsync<DateTime>("SELECT Day FROM game.MarketDays WITH (TABLOCKX, HOLDLOCK)", transaction: transaction)).ToHashSet();
        if (update.Days.Any(day => known.Contains(day.ToDateTime(TimeOnly.MinValue)))) return false;

        await connection.ExecuteAsync(
            "INSERT INTO game.MarketDays (Day, ClosedAt) VALUES (@Day, @Now)", update.Days.Select(day => new { Day = day.ToDateTime(TimeOnly.MinValue), Now = now }), transaction);
        await connection.ExecuteAsync(
            """
            UPDATE game.Symbols SET Name = @Name, Type = @Type, Currency = @Currency, UpdatedAt = @Now WHERE Symbol = @Symbol;
            IF @@ROWCOUNT = 0 INSERT INTO game.Symbols (Symbol, Name, Type, Currency, UpdatedAt) VALUES (@Symbol, @Name, @Type, @Currency, @Now);
            """,
            update.Symbols.Select(symbol => new { symbol.Symbol, symbol.Name, symbol.Type, symbol.Currency, Now = now }), transaction);
        await connection.ExecuteAsync("INSERT INTO game.Splits (Symbol, Day, Ratio) VALUES (@Symbol, @Day, @Ratio)", update.Splits, transaction);
        await connection.ExecuteAsync(
            """
            INSERT INTO game.Dividends (Symbol, Day, Amount, PaidOn)
            SELECT @Symbol, @Day, @Amount, @PaidOn WHERE NOT EXISTS (SELECT 1 FROM game.Dividends WHERE Symbol = @Symbol AND Day = @Day)
            """, update.Dividends, transaction);

        using (var bulk = new SqlBulkCopy(connection, SqlBulkCopyOptions.CheckConstraints, transaction) { DestinationTableName = "game.Prices", BulkCopyTimeout = 120 })
        {
            var table = new DataTable();
            table.Columns.Add("Day", typeof(DateTime));
            table.Columns.Add("Symbol", typeof(string));
            foreach (var column in new[] { "OpenPrice", "HighPrice", "LowPrice", "ClosePrice" }) table.Columns.Add(column, typeof(decimal));
            foreach (var row in update.Prices) table.Rows.Add(row.Day, row.Symbol, row.OpenPrice, row.HighPrice, row.LowPrice, row.ClosePrice);
            foreach (DataColumn column in table.Columns) bulk.ColumnMappings.Add(column.ColumnName, column.ColumnName);
            await bulk.WriteToServerAsync(table, cancellation);
        }
        await transaction.CommitAsync(cancellation);
        return true;
    }

    /// <summary>Forgets prices before this day, unless a running game still has to settle them.</summary>
    public async Task RemoveBeforeAsync(DateOnly day, CancellationToken cancellation)
    {
        await using var connection = await database.OpenAsync(cancellation);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            DECLARE @Oldest DATE = (SELECT MIN(LastDay) FROM game.Games WHERE Status = 'active');
            DECLARE @Before DATE = IIF(@Oldest < @Day, @Oldest, @Day);
            DELETE FROM game.Prices WHERE Day < @Before;
            DELETE FROM game.MarketDays WHERE Day < @Before;
            """, new { Day = day.ToDateTime(TimeOnly.MinValue) }, commandTimeout: 60, cancellationToken: cancellation));
    }
}
