using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceApi.Controllers;

/// <summary>Banks, brokers and other institutions of a profile. Deleting one keeps its accounts.</summary>
[Route("profiles/{profileId:int}/custodians")]
public sealed class CustodiansController(CustodianStore store) : ProfileItemsController<CustodianDto>(store);
