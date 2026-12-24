using System.Text.RegularExpressions;

namespace LibertyFinanceApi.Tests.Game;

/// <summary>Keeps the game and the regular app apart: neither may touch the other's tables or code.</summary>
public sealed partial class IsolationTests
{
    private static readonly string Root = ApiFactory.FindRepositoryRoot();

    private static IEnumerable<(string Path, string Text)> SourcesOf(string folder) =>
        Directory.GetFiles(Path.Combine(Root, folder), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !path.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .Select(path => (path, File.ReadAllText(path)));

    [GeneratedRegex(@"\b(?:FROM|JOIN|INTO|UPDATE)\s+(?!game\.|@|SET\b)([A-Za-z_\[]+\.?[A-Za-z_]*)")]
    private static partial Regex OtherTable();

    [Fact]
    public void GameCode_NamesOnlyTablesOfTheGame()
    {
        foreach (var (path, text) in SourcesOf("LibertyFinanceGame"))
        {
            Assert.DoesNotContain("dbo.", text);
            Assert.DoesNotContain("LibertyFinanceApi", text);
            if (path.Contains(Path.DirectorySeparatorChar + "Data" + Path.DirectorySeparatorChar)) Assert.Empty(OtherTable().Matches(text).Select(match => match.Value));
        }
    }

    [Fact]
    public void ApiCode_NeverTouchesTheGamesTables()
    {
        foreach (var (path, text) in SourcesOf("LibertyFinanceApi"))
        {
            Assert.DoesNotContain("game.", text, StringComparison.OrdinalIgnoreCase);
            // Its only door is AddGame in Program.cs.
            if (Path.GetFileName(path) != "Program.cs") Assert.DoesNotContain("LibertyFinanceGame", text);
        }
    }

    [Fact]
    public void GameProject_DoesNotReferenceTheApi() =>
        Assert.DoesNotContain(typeof(LibertyFinanceGame.Engine.Game).Assembly.GetReferencedAssemblies(), assembly => assembly.Name!.StartsWith("LibertyFinance", StringComparison.Ordinal));

    [Fact]
    public void GameTables_KnowNothingOfTheAppButTheUser()
    {
        var script = File.ReadAllText(Path.Combine(Root, "sql", "008-game.sql"));
        var references = Regex.Matches(script, @"REFERENCES\s+(\S+)").Select(match => match.Groups[1].Value).Distinct().Order();
        Assert.Equal(["dbo.Users", "game.Games"], references);
    }

    [Fact]
    public void StylesOfAccountAndGame_ShareNothingButTheUser()
    {
        var script = File.ReadAllText(Path.Combine(Root, "sql", "010-styles.sql"));
        Assert.Equal(["dbo.Users", "dbo.Users"], Regex.Matches(script, @"REFERENCES\s+(\S+)").Select(match => match.Groups[1].Value));
    }
}
