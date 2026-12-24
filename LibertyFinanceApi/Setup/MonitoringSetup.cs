using LibertyFinanceApi.Monitoring;

namespace LibertyFinanceApi.Setup;

/// <summary>Who uses the API and from where (the Requests table), and the cleaning up of old rows.</summary>
public static class MonitoringSetup
{
    public static IServiceCollection AddMonitoring(this IServiceCollection services)
    {
        services.AddHttpClient(nameof(IpLocator), client =>
        {
            client.BaseAddress = new Uri("https://get.geojs.io/");
            client.Timeout = TimeSpan.FromSeconds(10);
        });
        services.AddSingleton<IpLocator>();
        services.AddSingleton<RequestLog>();
        services.AddHostedService<RequestLogWorker>();
        services.AddHostedService<CleanupWorker>();
        return services;
    }
}
