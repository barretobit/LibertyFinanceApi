namespace LibertyFinanceApi.Dtos;

/// <summary>
/// A savings goal. Target is in the profile's main currency; Priority 1 is funded first.
/// Allocations are the accounts that fund it, saved with the goal, the first one drawn on first.
/// </summary>
public sealed record GoalDto
{
    public int? Id { get; init; }
    public required string Name { get; init; }
    public required decimal Target { get; init; }
    public required int Priority { get; init; }
    public IReadOnlyList<GoalAllocationDto> Allocations { get; init; } = [];
    public DateTime? CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
}
