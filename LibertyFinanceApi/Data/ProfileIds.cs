namespace LibertyFinanceApi.Data;

/// <summary>
/// The ids of the rows of profile @ProfileId, for the SQL of its lists. Every query there keeps to
/// these, so a request reaches no other profile's data. (RequireOwnProfile answers 404 before that
/// unless the profile is the user's.)
/// </summary>
public static class ProfileIds
{
    public const string Portfolios = "SELECT Id FROM dbo.Portfolios WHERE ProfileId = @ProfileId";
    public const string Custodians = "SELECT Id FROM dbo.Custodians WHERE ProfileId = @ProfileId";
    public const string Accounts = $"SELECT Id FROM dbo.Accounts WHERE PortfolioId IN ({Portfolios})";
    public const string ActiveAccounts = $"SELECT Id FROM dbo.Accounts WHERE DisabledOn IS NULL AND PortfolioId IN ({Portfolios})";
    public const string Assets = $"SELECT Id FROM dbo.Assets WHERE AccountId IN ({Accounts})";
    public const string Goals = "SELECT Id FROM dbo.Goals WHERE ProfileId = @ProfileId";
}
