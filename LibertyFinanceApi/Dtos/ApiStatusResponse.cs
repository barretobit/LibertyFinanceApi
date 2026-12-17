namespace LibertyFinanceApi.Dtos;

/// <summary>Answer to GET /: Version comes from the csproj, Commit from the git commit of the build.</summary>
public sealed record ApiStatusResponse(string Name, string Status, string Version, string? Commit);
