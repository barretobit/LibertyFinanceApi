using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceApi.Controllers;

/// <summary>Items of Tangible Asset and Real Estate accounts.</summary>
[Route("profiles/{profileId:int}/assets")]
public sealed class AssetsController(AssetStore store) : ProfileItemsController<AssetDto>(store);
