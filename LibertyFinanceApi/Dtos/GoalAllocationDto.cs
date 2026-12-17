namespace LibertyFinanceApi.Dtos;

/// <summary>The share of an account's value (0 to 100%) that funds a goal.</summary>
public sealed record GoalAllocationDto
{
    public required int AccountId { get; init; }
    public required decimal SharePercent { get; init; }
}
