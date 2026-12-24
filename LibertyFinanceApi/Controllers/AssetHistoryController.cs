using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceApi.Controllers;

/// <summary>Dated values and mortgages of assets.</summary>
[Route("profiles/{profileId:int}/asset-history")]
public sealed class AssetHistoryController(AssetHistoryStore store) : ProfileItemsController<AssetHistoryDto>(store);
