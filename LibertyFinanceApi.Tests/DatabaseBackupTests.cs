using System.Diagnostics;
using System.Net.Http.Json;
using Dapper;
using Microsoft.Data.SqlClient;

namespace LibertyFinanceApi.Tests;

/// <summary>
/// backup-database.ps1 on the throwaway test database: its file, executed on a new empty
/// database, must give the same tables, rules and rows.
/// </summary>
public sealed class DatabaseBackupTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string LocalDatabaseServer = @"Server=(localdb)\MSSQLLocalDB;Integrated Security=true;TrustServerCertificate=true";

    // Everything that defines a table, as text to compare: columns, constraints, indexes, next ids.
    private const string SchemaQuery =
        """
        SELECT CONCAT(OBJECT_NAME(c.object_id), '.', c.name, ' ', TYPE_NAME(c.user_type_id), ' ', c.max_length, ' ', c.precision, ' ', c.scale, ' ',
                      c.is_nullable, ' ', c.collation_name, ' ', c.is_identity, ' ', OBJECT_DEFINITION(c.default_object_id))
        FROM sys.columns c JOIN sys.tables t ON t.object_id = c.object_id
        UNION ALL
        SELECT CONCAT(OBJECT_NAME(parent_object_id), ' ', name, ' ', definition) FROM sys.check_constraints
        UNION ALL
        SELECT CONCAT(OBJECT_NAME(f.parent_object_id), ' ', f.name, ' ', OBJECT_NAME(f.referenced_object_id), ' ', f.delete_referential_action_desc COLLATE DATABASE_DEFAULT, ' ',
                      f.is_not_trusted, ' ', COL_NAME(k.parent_object_id, k.parent_column_id))
        FROM sys.foreign_keys f JOIN sys.foreign_key_columns k ON k.constraint_object_id = f.object_id
        UNION ALL
        SELECT CONCAT(OBJECT_NAME(i.object_id), ' ', i.name, ' ', i.type_desc COLLATE DATABASE_DEFAULT, ' ', i.is_unique, ' ', i.is_primary_key, ' ', k.key_ordinal, ' ', COL_NAME(k.object_id, k.column_id))
        FROM sys.indexes i JOIN sys.index_columns k ON k.object_id = i.object_id AND k.index_id = i.index_id JOIN sys.tables t ON t.object_id = i.object_id
        ORDER BY 1
        """;

    private static async Task<string> RunBackupAsync(string connectionString, string outputFolder)
    {
        var start = new ProcessStartInfo("powershell") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[]
                 {
                     "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(ApiFactory.FindRepositoryRoot(), "backup-database.ps1"),
                     "-ConnectionString", connectionString, "-OutputFolder", outputFolder,
                 })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, await output + await errors);
        return await File.ReadAllTextAsync(Assert.Single(Directory.GetFiles(outputFolder, "*.sql")));
    }

    private static async Task<Dictionary<string, string?>> ReadRowsAsync(SqlConnection connection)
    {
        var rows = new Dictionary<string, string?>();
        // dbo tables by their name alone; the game's tables with their schema.
        foreach (var (schema, table) in (await connection.QueryAsync<(string, string)>("SELECT SCHEMA_NAME(schema_id), name FROM sys.tables ORDER BY name")).ToList())
        {
            var key = schema == "dbo" ? table : schema + "." + table;
            rows[key] = string.Concat(await connection.QueryAsync<string>($"SELECT * FROM [{schema}].[{table}] ORDER BY 1, 2 FOR JSON PATH, INCLUDE_NULL_VALUES"));
            rows[key + " next id"] = await connection.ExecuteScalarAsync<string?>("SELECT CONVERT(VARCHAR(40), IDENT_CURRENT(@Table))", new { Table = schema + "." + table });
        }
        return rows;
    }

    [Fact]
    public async Task Backup_RestoresTheSameDatabase()
    {
        var client = await factory.CreateSignedInClientAsync();
        var texts = new[] { "Straße, l'épargne, 日本, 🏦", "Two\r\nGO\r\nlines", "$(NotAVariable) and 'quotes'", "", "tab\there" };
        foreach (var notes in texts)
        {
            var profile = await client.PostAsJsonAsync("/profiles", new { name = "Profile " + Array.IndexOf(texts, notes), mainCurrency = "CHF" });
            var custodian = await client.PostAsJsonAsync(profile.Headers.Location + "/custodians", new { name = "Bank", notes });
            custodian.EnsureSuccessStatusCode();
        }
        // Two tables of the same name, each in its own schema.
        (await client.PutAsJsonAsync("/style", new { theme = "dark" })).EnsureSuccessStatusCode();
        (await client.PutAsJsonAsync("/game/style", new { surface = "onyx" })).EnsureSuccessStatusCode();
        await using var source = new SqlConnection(factory.ConnectionString);
        await source.ExecuteAsync(
            """
            -- More rows than one INSERT of the backup holds, with every kind of number and date.
            INSERT INTO dbo.Incomes (ProfileId, Month, Date, Source, Amount, Currency, Notes, CreatedAt, UpdatedAt)
            SELECT TOP 250 (SELECT MIN(Id) FROM dbo.Profiles), '2026-02', IIF(ROW_NUMBER() OVER (ORDER BY o.object_id) % 2 = 0, NULL, '2026-02-28'), N'Salary',
                   123456789012345.6789 - ROW_NUMBER() OVER (ORDER BY o.object_id) * 0.0001, 'CHF', N'', '2026-02-28T23:59:59.9999999', SYSUTCDATETIME()
            FROM sys.all_objects o;
            -- The last ids given belong to deleted rows; Debts had one row and has none now.
            DELETE FROM dbo.Incomes WHERE Id = (SELECT MAX(Id) FROM dbo.Incomes);
            INSERT INTO dbo.Debts (ProfileId, Description, Person, Direction, Amount, Currency, Date, Notes, CreatedAt, UpdatedAt)
            VALUES ((SELECT MIN(Id) FROM dbo.Profiles), N'Dinner', N'Ana', 'owed', 50, 'CHF', '2026-01-10', N'', SYSUTCDATETIME(), SYSUTCDATETIME());
            DELETE FROM dbo.Debts;
            """);

        var outputFolder = Directory.CreateTempSubdirectory("liberty-finance-backup-test").FullName;
        var restoredName = "LibertyFinanceApiTests_" + Guid.NewGuid().ToString("N");
        await using var master = new SqlConnection(LocalDatabaseServer + ";Database=master");
        try
        {
            var backup = await RunBackupAsync(factory.ConnectionString, outputFolder);
            await master.ExecuteAsync("CREATE DATABASE [" + restoredName + "]");
            await using var restored = new SqlConnection(LocalDatabaseServer + ";Database=" + restoredName);
            await restored.ExecuteAsync(backup);

            Assert.Equal(await source.QueryAsync<string>(SchemaQuery), await restored.QueryAsync<string>(SchemaQuery));
            var expected = await ReadRowsAsync(source);
            var actual = await ReadRowsAsync(restored);
            Assert.Contains("日本", expected["Custodians"]);
            Assert.Contains("dark", expected["Styles"]);
            Assert.Contains("onyx", expected["game.Styles"]);
            // A used and now empty table: SQL Server says its next id itself, not the last one given.
            Assert.Equal(1, int.Parse(expected["Debts next id"]!));
            Assert.Equal(2, int.Parse(actual["Debts next id"]!));
            expected.Remove("Debts next id");
            actual.Remove("Debts next id");
            Assert.Equal(expected, actual);

            // Never on top of a database in use.
            var refusal = await Assert.ThrowsAsync<SqlException>(() => restored.ExecuteAsync(backup));
            Assert.Contains("already has tables", refusal.Message);
        }
        finally
        {
            Directory.Delete(outputFolder, recursive: true);
            SqlConnection.ClearAllPools();
            await master.ExecuteAsync(
                "IF DB_ID(N'" + restoredName + "') IS NOT NULL BEGIN ALTER DATABASE [" + restoredName + "] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [" + restoredName + "] END");
        }
    }
}
