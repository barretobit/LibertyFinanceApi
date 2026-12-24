using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceApi.Controllers;

/// <summary>Planned expenses of a profile.</summary>
[Route("profiles/{profileId:int}/expenses")]
public sealed class ExpensesController(ExpenseStore store) : ProfileItemsController<ExpenseDto>(store);
