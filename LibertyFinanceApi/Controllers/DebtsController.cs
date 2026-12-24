using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceApi.Controllers;

/// <summary>Money owed between the user and other people.</summary>
[Route("profiles/{profileId:int}/debts")]
public sealed class DebtsController(DebtStore store) : ProfileItemsController<DebtDto>(store);
