using LibertyFinanceApi.Data;

namespace LibertyFinanceApi.Setup;

/// <summary>The database: the connection, the clock and one store per table.</summary>
public static class DataSetup
{
    /// <summary>
    /// A local run works on the LIVE database when appsettings.Production.json is there: what is
    /// changed locally is changed for everybody. Remove the call in Program.cs to stop that.
    /// </summary>
    public static void UseLiveDatabaseInDevelopment(this WebApplicationBuilder builder)
    {
        if (!builder.Environment.IsDevelopment()) return;

        var productionSettings = new ConfigurationBuilder()
            .SetBasePath(builder.Environment.ContentRootPath)
            .AddJsonFile("appsettings.Production.json", optional: true)
            .Build();
        var liveConnectionString = productionSettings.GetConnectionString(DatabaseConnectionFactory.ConnectionStringName);
        if (!string.IsNullOrWhiteSpace(liveConnectionString))
            builder.Configuration["ConnectionStrings:" + DatabaseConnectionFactory.ConnectionStringName] = liveConnectionString;
    }

    public static IServiceCollection AddData(this IServiceCollection services)
    {
        // One clock for every time the API writes (all UTC); the database fills in no time itself.
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<DatabaseConnectionFactory>();

        services.AddScoped<UserStore>();
        services.AddScoped<StyleStore>();
        services.AddScoped<SessionStore>();
        services.AddScoped<ProfileStore>();
        services.AddScoped<ProfileDataStore>();
        services.AddScoped<CustodianStore>();
        services.AddScoped<PortfolioStore>();
        services.AddScoped<AccountStore>();
        services.AddScoped<TransactionStore>();
        services.AddScoped<AssetStore>();
        services.AddScoped<AssetHistoryStore>();
        services.AddScoped<IncomeStore>();
        services.AddScoped<ExpenseStore>();
        services.AddScoped<DebtStore>();
        services.AddScoped<GoalStore>();
        services.AddScoped<LogStore>();
        services.AddScoped<RequestStore>();
        return services;
    }
}
