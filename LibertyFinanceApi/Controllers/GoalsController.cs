using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceApi.Controllers;

/// <summary>Savings goals, each saved with its allocations.</summary>
[Route("profiles/{profileId:int}/goals")]
public sealed class GoalsController(GoalStore store) : ProfileItemsController<GoalDto>(store);
