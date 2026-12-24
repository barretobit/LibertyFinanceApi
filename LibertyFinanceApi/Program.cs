using LibertyFinanceApi.Middleware;
using LibertyFinanceApi.Setup;
using LibertyFinanceGame;

var builder = WebApplication.CreateBuilder(args);
builder.UseLiveDatabaseInDevelopment();

builder.Services.AddData();
builder.Services.AddApiControllers();
builder.Services.AddSecurity(builder.Configuration);
builder.Services.AddMonitoring();

// The game under /game: its own project, tables and rules. It only gets to know who is signed in.
builder.Services.AddGame();

// Lists of transactions shrink to a fraction of their size. Safe over HTTPS here: the session key
// travels in a header no other website can make the browser send.
builder.Services.AddResponseCompression(options => options.EnableForHttps = true);

var app = builder.Build();

// The order matters: a request goes through these from top to bottom, its answer from bottom to top.
app.UseMiddleware<RequestLoggingMiddleware>();
app.UseResponseCompression();
// Inside the compression, as it must see the answers before they are compressed.
app.UseMiddleware<ErrorLoggingMiddleware>();
app.UseSecurityHeaders();
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseCors();
// Before the authentication, which asks the database: a refused request costs no query.
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.Run();

public partial class Program;
