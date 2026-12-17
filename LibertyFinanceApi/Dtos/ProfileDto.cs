namespace LibertyFinanceApi.Dtos;

/// <summary>One profile of a user: a separate set of finances with its own main currency.</summary>
public sealed record ProfileDto
{
    public int? Id { get; init; }
    public required string Name { get; init; }
    public required string MainCurrency { get; init; }
    public DateTime? CreatedAt { get; init; }
    public DateTime? UpdatedAt { get; init; }
}
