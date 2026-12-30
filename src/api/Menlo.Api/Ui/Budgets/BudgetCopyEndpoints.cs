using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Ui.Components;
using Microsoft.AspNetCore.Mvc;
using System.Globalization;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The year copy checklist page and its confirmation. Both call the handlers behind the JSON endpoints.
/// </summary>
internal static class BudgetCopyEndpoints
{
    public static RouteGroupBuilder MapBudgetCopyPages(this RouteGroupBuilder budgets)
    {
        budgets.MapGet("{year:int}/copy", Page);
        budgets.MapPost("{year:int}/copy", Confirm);

        return budgets;
    }

    private static async Task<IResult> Page(
        int year,
        HttpContext context,
        [FromServices] BudgetHandlers handlers,
        CancellationToken cancellationToken)
    {
        CopyChecklistDto? checklist = await handlers.GetCopyChecklistAsync(year, cancellationToken);
        if (checklist is null)
        {
            return Results.NotFound();
        }

        return Render.Page<BudgetCopyPage>(
            context,
            BudgetCopyPageModel.For(year, checklist, await handlers.YearsAsync(cancellationToken)));
    }

    private static async Task<IResult> Confirm(
        int year,
        HttpContext context,
        [FromServices] BudgetHandlers handlers,
        CancellationToken cancellationToken)
    {
        CopyChecklistDto? checklist = await handlers.GetCopyChecklistAsync(year, cancellationToken);
        if (checklist is null)
        {
            return Results.NotFound();
        }

        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        HashSet<string> happened = [.. form["realized"].Select(v => v ?? string.Empty)];
        HashSet<string> kept = [.. form["keep"].Select(v => v ?? string.Empty)];
        HashSet<string> followers = [.. form["follows"].Select(v => v ?? string.Empty)];

        // Each unchecked box is an answer too: a trigger that hasn't happened, an event line to dismiss, a line that
        // doesn't follow inflation
        CopyBudgetRequest request = new(
            [.. checklist.Triggers
                .Where(t => t.State == TriggerState.Expected)
                .Select(t => new CopyTriggerChoiceDto(t.Id, happened.Contains(t.Id.ToString())))],
            [.. checklist.EventLines.Select(l => new CopyEventLineChoiceDto(l.Id, kept.Contains(l.Id.ToString())))],
            form["dismissZero"].ToString() == "true",
            [.. checklist.InflationLines.Where(l => followers.Contains(l.Id.ToString())).Select(l => l.Id)]);

        Result<BudgetDto, BudgetError> copied = await handlers.CopyToNextYearAsync(year, request, cancellationToken);
        if (copied.IsSuccess)
        {
            Flash.Set(context, $"The {copied.Value.Year.ToString(CultureInfo.InvariantCulture)} budget is ready.");
            return Navigate.To(context, new BudgetQuery(copied.Value.Year).Url());
        }

        return new HxResponse().Toast(copied.Error.Message, MnlTone.Error).NoContent(context);
    }
}
