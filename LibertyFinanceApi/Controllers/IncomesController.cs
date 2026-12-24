using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceApi.Controllers;

/// <summary>Monthly incomes of a profile.</summary>
[Route("profiles/{profileId:int}/incomes")]
public sealed class IncomesController(IncomeStore store) : ProfileItemsController<IncomeDto>(store);
