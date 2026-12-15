using System.Threading.RateLimiting;
using LibertyFinanceApi;
using LibertyFinanceApi.Auth;
using LibertyFinanceApi.Database;
using LibertyFinanceApi.Sessions;
using LibertyFinanceApi.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;

var builder = WebApplication.CreateBuilder(args);

if (builder.Environment.IsDevelopment())
{
    var productionSettings = new ConfigurationBuilder()
        .SetBasePath(builder.Environment.ContentRootPath)
        .AddJsonFile("appsettings.Production.json", optional: true)
        .Build();
    var liveConnectionString = productionSettings.GetConnectionString(DatabaseConnectionFactory.ConnectionStringName);
    if (!string.IsNullOrWhiteSpace(liveConnectionString))
        builder.Configuration["ConnectionStrings:" + DatabaseConnectionFactory.ConnectionStringName] = liveConnectionString;
}

builder.Services.AddSingleton<DatabaseConnectionFactory>();
builder.Services.AddScoped<UserStore>();
builder.Services.AddScoped<SessionStore>();
builder.Services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();

// Requests sign in with a session key in the Authorization header (no cookies).
builder.Services
    .AddAuthentication(SessionAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, SessionAuthenticationHandler>(SessionAuthenticationHandler.SchemeName, null);
builder.Services.AddAuthorization();

// Register and login: a fixed number of requests per minute per client IP.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(AuthEndpoints.RateLimitPolicy, httpContext =>
    {
        var requestsPerMinute = httpContext.RequestServices
            .GetRequiredService<IConfiguration>()
            .GetValue("RateLimiting:AuthRequestsPerMinute", 10);
        var clientAddress = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(clientAddress, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = requestsPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        });
    });
});

// Only the listed websites may call the API from a browser.
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
    .WithOrigins(allowedOrigins)
    .WithMethods("GET", "POST")
    .WithHeaders("Content-Type", "Authorization")));

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapGet("/", () => Results.Ok(new
{
    name = "LibertyFinance API",
    status = "ok",
    version = ApiVersion.Version,
    commit = ApiVersion.Commit,
}));
app.MapAuthEndpoints();

app.Run();

public partial class Program;
