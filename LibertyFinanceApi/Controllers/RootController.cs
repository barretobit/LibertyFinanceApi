using LibertyFinanceApi.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceApi.Controllers;

/// <summary>GET /: shows the API is up, and which version and commit are deployed.</summary>
[ApiController]
[AllowAnonymous]
[Route("")]
public sealed class RootController : ControllerBase
{
    [HttpGet]
    public ApiStatusResponse Get() => new("LibertyFinance API", "ok", ApiVersion.Version, ApiVersion.Commit);
}
