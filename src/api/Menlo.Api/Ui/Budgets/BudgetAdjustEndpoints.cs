using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;
using System.Globalization;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The budget page's Adjust panel, opened from a line in a category's form: it lists the kinds of change a line takes
/// and holds each one's form. "From a month onwards" calls the same commit handler as the JSON endpoint, for the one
/// line.
/// </summary>
internal static class BudgetAdjustEndpoints
{
    public static RouteGroupBuilder MapBudgetAdjustPages(this RouteGroupBuilder budgets)
    {
        budgets.MapGet("{year:int}/lines/{lineId:guid}/adjust", Panel);
        budgets.MapGet("{year:int}/lines/{lineId:guid}/adjust/from-month", FromMonthForm);
        budgets.MapPost("{year:int}/lines/{lineId:guid}/adjust/from-month", FromMonth);

        return budgets;
    }

    private static async Task<IResult> Panel(
        int year,
        Guid lineId,
        HttpContext context,
        BudgetPlanHandlers planHandlers,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line) = await FindAsync(year, lineId, planHandlers, cancellationToken);
        return line is null
            ? Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)))
            : Render.Fragment<BudgetAdjustPanel>(BudgetAdjustPanelModel.For(year, line));
    }

    private static async Task<IResult> FromMonthForm(
        int year,
        Guid lineId,
        HttpContext context,
        BudgetPlanHandlers planHandlers,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line) = await FindAsync(year, lineId, planHandlers, cancellationToken);
        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        return Render.Fragment<BudgetAdjustFromForm>(
            BudgetAdjustFromFormModel.For(year, line, BudgetCalendar.CurrentMonth(time.GetUtcNow())));
    }

    private static async Task<IResult> FromMonth(
        int year,
        Guid lineId,
        HttpContext context,
        BudgetPlanHandlers planHandlers,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        (PlanDto? plan, PlanLineDto? line) = await FindAsync(year, lineId, planHandlers, cancellationToken);
        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        string fromText = form["fromMonth"].ToString();
        string amountText = form["amount"].ToString();
        FormErrors errors = FormErrors.None;

        bool monthOk = int.TryParse(fromText, NumberStyles.None, CultureInfo.InvariantCulture, out int fromMonth)
            && BudgetPlanFormModel.OpenMonths(year, currentMonth).Contains(fromMonth);
        if (!monthOk)
        {
            errors = errors.Add("fromMonth", "Choose a month from this month to December.");
        }

        decimal amount = 0;
        if (!MoneyFormat.TryParse(amountText, out amount))
        {
            errors = errors.Add("amount", "Enter an amount in rand, such as 2 200.00. Enter 0 to end the line.");
        }
        else if (amount < 0)
        {
            errors = errors.Add("amount", "An amount can't be below zero.");
        }

        if (errors.IsValid)
        {
            Result<CommitDto, BudgetError> committed = await planHandlers.CommitAsync(
                year,
                new CommitRequest(fromMonth, [new LineAmountDto(lineId, amount)]),
                cancellationToken);
            if (committed.IsSuccess)
            {
                return new HxResponse()
                    .Toast($"Saved {line.Name} from {BudgetPlanFormModel.MonthName(year, fromMonth)}.")
                    .ClosePanel()
                    .Raise(UiEvents.BudgetChanged)
                    .NoContent(context);
            }

            if (committed.Error is BudgetNotFoundError or LineNotFoundError)
            {
                return Gone(context, committed.Error);
            }

            errors = committed.Error switch
            {
                InvalidMonthError or CommitMonthFrozenError => FormErrors.None.Add("fromMonth", committed.Error.Message),
                _ => FormErrors.None.AddForm(committed.Error.Message)
            };
        }

        return Render.Invalid<BudgetAdjustFromForm>(BudgetAdjustFromFormModel.For(year, line, currentMonth, fromText, amountText, errors));
    }

    private static async Task<(PlanDto? Plan, PlanLineDto? Line)> FindAsync(
        int year,
        Guid lineId,
        BudgetPlanHandlers planHandlers,
        CancellationToken cancellationToken)
    {
        PlanDto? plan = await planHandlers.GetAsync(year, cancellationToken);
        PlanLineDto? line = plan?.Categories.SelectMany(category => category.Lines).FirstOrDefault(l => l.Id == lineId);
        return (plan, line);
    }

    // Nothing to show in the panel: say why, close it, and reload the frame so the page catches up
    private static IResult Gone(HttpContext context, BudgetError error) =>
        new HxResponse()
            .Toast(error.Message, MnlTone.Error)
            .ClosePanel()
            .Raise(UiEvents.BudgetChanged)
            .NoContent(context);
}
