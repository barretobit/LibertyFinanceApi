using System.Threading.RateLimiting;
using LibertyFinanceApi.Auth;
using LibertyFinanceApi.Controllers;
using LibertyFinanceApi.Data;
using LibertyFinanceApi.Filters;
using LibertyFinanceApi.Middleware;
using LibertyFinanceGame;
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

// One clock for every time the API writes (all UTC); the database fills in no time itself.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<DatabaseConnectionFactory>();
builder.Services.AddScoped<UserStore>();
builder.Services.AddScoped<SessionStore>();
builder.Services.AddScoped<ProfileStore>();
builder.Services.AddScoped<ProfileDataStore>();
builder.Services.AddScoped<CustodianStore>();
builder.Services.AddScoped<PortfolioStore>();
builder.Services.AddScoped<AccountStore>();
builder.Services.AddScoped<TransactionStore>();
builder.Services.AddScoped<AssetStore>();
builder.Services.AddScoped<AssetHistoryStore>();
builder.Services.AddScoped<IncomeStore>();
builder.Services.AddScoped<ExpenseStore>();
builder.Services.AddScoped<DebtStore>();
builder.Services.AddScoped<GoalStore>();
builder.Services.AddScoped<LogStore>();
builder.Services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();

// A request body must have every `required` field, and null only where the type allows it,
// or the answer is 400. MVC's own implicit [Required] is off: it would refuse empty notes.
builder.Services
    .AddControllers(options =>
    {
        options.Filters.Add<DatabaseRuleExceptionFilter>();
        options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
    })
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.RespectNullableAnnotations = true;
        options.JsonSerializerOptions.Converters.Add(new UtcDateTimeConverter());
    });

// Requests sign in with a session key in the Authorization header (no cookies).
builder.Services
    .AddAuthentication(SessionAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, SessionAuthenticationHandler>(SessionAuthenticationHandler.SchemeName, null);
builder.Services.AddAuthorization();

// Register and login: a fixed number of requests per minute per client IP.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(AuthController.RateLimitPolicy, httpContext =>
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

// The game under /game: its own project, tables and rules. It only gets to know who is signed in.
builder.Services.AddGame();

// Lists of transactions shrink to a fraction of their size. Safe over HTTPS here: the session key
// travels in a header no other website can make the browser send.
builder.Services.AddResponseCompression(options => options.EnableForHttps = true);

// Only the listed websites may call the API from a browser. It asks for permission before each
// call (a preflight), and remembers the answer per address for this long (Chrome: 2 hours at most).
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
    .WithOrigins(allowedOrigins)
    .WithMethods("GET", "POST", "PUT", "DELETE")
    .WithHeaders("Content-Type", "Authorization")
    .SetPreflightMaxAge(TimeSpan.FromHours(2))));

var app = builder.Build();

// Outside the error log, which must see the answers before they are compressed.
app.UseResponseCompression();

// Before all that follows, so it sees every answer: logs each error in the Logs table and turns a crash into a 500.
app.UseMiddleware<ErrorLoggingMiddleware>();

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapControllers();

app.Run();

public partial class Program;
