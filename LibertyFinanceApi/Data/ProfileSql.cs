using Dapper;

namespace LibertyFinanceApi.Data;

/// <summary>
/// SQL shared by the stores of profile data. Every query there keeps to the ids below,
/// the rows of profile @ProfileId, so a request reaches no other profile's data.
/// (RequireOwnProfile answers 404 before that unless the profile is the user's.)
/// </summary>
public static class ProfileSql
{
    public const string PortfolioIds = "SELECT Id FROM dbo.Portfolios WHERE ProfileId = @ProfileId";
    public const string CustodianIds = "SELECT Id FROM dbo.Custodians WHERE ProfileId = @ProfileId";
    public const string AccountIds = $"SELECT Id FROM dbo.Accounts WHERE PortfolioId IN ({PortfolioIds})";
    public const string ActiveAccountIds = $"SELECT Id FROM dbo.Accounts WHERE DisabledOn IS NULL AND PortfolioId IN ({PortfolioIds})";
    public const string AssetIds = $"SELECT Id FROM dbo.Assets WHERE AccountId IN ({AccountIds})";

    /// <summary>The item's fields as SQL parameters, plus @ProfileId and @Now (the API clock, UTC).</summary>
    public static DynamicParameters Parameters(object item, int profileId, TimeProvider clock)
    {
        var parameters = new DynamicParameters(item);
        parameters.Add("ProfileId", profileId);
        parameters.Add("Now", clock.GetUtcNow().UtcDateTime);
        return parameters;
    }
}
