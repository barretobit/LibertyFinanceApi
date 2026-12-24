namespace LibertyFinanceApi.Dtos;

/// <summary>An item of one of a profile's lists. Id is null in a request: it comes from the URL or the database.</summary>
public interface IProfileItem
{
    int? Id { get; }
}
