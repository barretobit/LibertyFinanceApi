using System.Threading.RateLimiting;
using LibertyFinanceGame.Controllers;
using LibertyFinanceGame.Data;
using LibertyFinanceGame.Markets;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LibertyFinanceGame;

/// <summary>The only door between the API and the game: Program.cs calls AddGame, and the game brings all the rest.</summary>
public static class GameSetup
{
    public static IServiceCollection AddGame(this IServiceCollection services)
    {
        services.AddControllers().AddApplicationPart(typeof(GameSetup).Assembly);
        services.AddMemoryCache();
        services.AddSingleton<GameDatabase>();
        services.AddSingleton<MarketStore>();
        services.AddSingleton<MarketData>();
        services.AddScoped<GameStore>();
        services.AddScoped<PlayerStore>();
        services.AddScoped<StyleStore>();
        services.AddScoped<GameService>();
        services.AddHostedService<GameWorker>();

        services.AddHttpClient(nameof(RandataFeed), client =>
        {
            client.BaseAddress = new Uri("https://randata.runasp.net/");
            client.Timeout = TimeSpan.FromSeconds(60);
        });
        services.AddHttpClient(nameof(YahooQuotes), client =>
        {
            client.BaseAddress = new Uri("https://query1.finance.yahoo.com/");
            // It refuses requests without a name of the client. The same one as Randata's.
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0");
        });
        services.AddSingleton<IMarketFeed>(provider => new RandataFeed(provider.GetRequiredService<IHttpClientFactory>()));
        services.AddSingleton<ILiveQuotes>(provider => ActivatorUtilities.CreateInstance<YahooQuotes>(provider));

        services.Configure<RateLimiterOptions>(options => options.AddPolicy(GameControllerBase.RateLimitPolicy, context =>
        {
            var requestsPerMinute = context.RequestServices.GetRequiredService<IConfiguration>().GetValue("RateLimiting:GameRequestsPerMinute", 120);
            // Per session key: who the player is, is only looked up for a request that may go on.
            string? sessionKey = context.Request.Headers.Authorization;
            var player = sessionKey ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            return RateLimitPartition.GetFixedWindowLimiter("game:" + player, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = requestsPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0,
            });
        }));
        return services;
    }
}
