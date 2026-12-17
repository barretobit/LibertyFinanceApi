namespace LibertyFinanceApi.Data;

/// <summary>A session that has not expired.</summary>
public sealed record ActiveSession(int Id, int UserId, DateTime LastUsedAt);
