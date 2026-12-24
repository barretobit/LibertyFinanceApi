using System.Text.RegularExpressions;
using LibertyFinanceApi.Dtos;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Data.SqlClient;

namespace LibertyFinanceApi.Filters;

/// <summary>
/// The CHECK, UNIQUE and FOREIGN KEY constraints in sql/ are the rules for the data. A write
/// that breaks one is answered 400 (or 409 for a duplicate), naming the rule, instead of 500.
/// </summary>
public sealed partial class DatabaseRuleExceptionFilter : IExceptionFilter
{
    // SQL Server error numbers.
    private const int ConstraintConflict = 547;
    private const int UniqueConstraintViolation = 2627;
    private const int UniqueIndexViolation = 2601;
    private const int TextTooLong = 2628;
    private const int NumberTooLarge = 8115;
    private const int WholeNumberTooLarge = 220;

    public void OnException(ExceptionContext context)
    {
        if (context.Exception is not SqlException exception) return;

        var rule = RuleName().Match(exception.Message).Value;
        context.Result = exception.Number switch
        {
            ConstraintConflict => new BadRequestObjectResult(new ErrorResponse("Breaks rule " + rule + ".")),
            UniqueConstraintViolation or UniqueIndexViolation => new ConflictObjectResult(new ErrorResponse("Already exists (" + rule + ").")),
            TextTooLong => new BadRequestObjectResult(new ErrorResponse("A text is too long.")),
            NumberTooLarge or WholeNumberTooLarge => new BadRequestObjectResult(new ErrorResponse("A number is too large.")),
            _ => null,
        };
        context.ExceptionHandled = context.Result is not null;
    }

    // Constraint names in sql/ start with CK_, UQ_, PK_ or FK_.
    [GeneratedRegex(@"\b(?:CK|UQ|PK|FK)_\w+")]
    private static partial Regex RuleName();
}
