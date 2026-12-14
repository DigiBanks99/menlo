// PROTOTYPE, throwaway: branch prototype/1049-percentage-lines. Never merge. See PrototypePercent.cs.
// Variant A: "As a percentage of another line" in a line's Adjust panel, shaped like the yearly-change form: what the
// line follows now, with a button that stops it, then the percentage and what it is of, with the amount it would plan.
using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Budgets;

/// <summary>PROTOTYPE. The percentage form in a line's Adjust panel.</summary>
public sealed record PrototypeAdjustFormModel(
    string Action,
    string RefreshUrl,
    string LineName,
    string? Current,
    string ClearUrl,
    string ClearLabel,
    string Rate,
    string Base,
    IReadOnlyList<MnlOption> Options,
    string? Preview,
    FormErrors Errors)
{
    public static string FormUrl(int year, Guid lineId) => $"{BudgetAdjustPanelModel.Url(year, lineId)}/percentage";

    internal static PrototypeAdjustFormModel For(int year, PrototypeSnapshot s, PlanLineDto line, string? rate = null, string? key = null, FormErrors? errors = null)
    {
        PrototypeFollow? follow = s.Of(line.Id);
        rate ??= follow is null ? "" : PrototypePercent.Rate(follow.Rate);
        key ??= follow?.Base ?? "";

        // What it would plan in the first month that can change, worked out from what was chosen
        string? preview = null;
        int first = BudgetPlanFormModel.OpenMonths(year, s.CurrentMonth).FirstOrDefault();
        if (first > 0 && s.Problem(line.Id, rate, key, out PrototypeFollow? chosen) is null && chosen is not null)
        {
            decimal amount = decimal.Round(s.BaseMonths(chosen.Base)[first - 1] * chosen.Rate / 100m, 2);
            preview = $"{line.Name} would plan {MoneyFormat.Rand(amount)} in {BudgetPlanFormModel.MonthName(year, first)}, and follow {s.BaseName(chosen.Base)} every month after.";
        }

        return new(
            FormUrl(year, line.Id),
            $"{FormUrl(year, line.Id)}?refresh=1",
            line.Name,
            follow is null ? null : s.Describe(follow),
            FormUrl(year, line.Id),
            $"Stop {line.Name} following {(follow is null ? "" : s.BaseName(follow.Base))}",
            rate,
            key,
            s.Options(line.Id),
            preview,
            errors ?? FormErrors.None);
    }
}

internal static class PrototypeAdjustEndpoints
{
    public static RouteGroupBuilder MapPrototypePercentAdjust(this RouteGroupBuilder budgets)
    {
        budgets.MapGet("{year:int}/lines/{lineId:guid}/adjust/percentage", Form);
        budgets.MapPost("{year:int}/lines/{lineId:guid}/adjust/percentage", Save);
        budgets.MapDelete("{year:int}/lines/{lineId:guid}/adjust/percentage", Clear);
        return budgets;
    }

    private static async Task<IResult> Form(int year, Guid lineId, HttpContext context)
    {
        if (await PrototypePercent.LoadAsync(context, year) is not { } s || s.Line(lineId) is not { } line)
        {
            return Results.NotFound();
        }

        // Asked again as the person chooses, to show the amount it would plan
        return context.Request.Query.ContainsKey("refresh")
            ? Render.Fragment<PrototypeAdjustForm>(PrototypeAdjustFormModel.For(year, s, line, context.Request.Query["rate"], context.Request.Query["base"]))
            : Render.Fragment<PrototypeAdjustForm>(PrototypeAdjustFormModel.For(year, s, line));
    }

    private static async Task<IResult> Save(int year, Guid lineId, HttpContext context)
    {
        IFormCollection form = await context.Request.ReadFormAsync(context.RequestAborted);
        if (await PrototypePercent.LoadAsync(context, year) is not { } s || s.Line(lineId) is not { } line)
        {
            return Results.NotFound();
        }

        string rate = form["rate"].ToString();
        string key = form["base"].ToString();
        string? problem = s.Problem(lineId, rate, key, out PrototypeFollow? follow);
        if (problem is not null || follow is null)
        {
            return Render.Invalid<PrototypeAdjustForm>(
                PrototypeAdjustFormModel.For(year, s, line, rate, key, FormErrors.None.AddForm(problem ?? "Choose a line.")));
        }

        PrototypePercent.Set(lineId, follow);
        return new HxResponse()
            .Toast($"{line.Name} is now {s.Describe(follow)}.")
            .ClosePanel()
            .Raise(UiEvents.BudgetChanged)
            .NoContent(context);
    }

    private static async Task<IResult> Clear(int year, Guid lineId, HttpContext context)
    {
        if (await PrototypePercent.LoadAsync(context, year) is not { } s || s.Line(lineId) is not { } line)
        {
            return Results.NotFound();
        }

        PrototypePercent.Clear(lineId);
        return new HxResponse()
            .Toast($"{line.Name} no longer follows another line. Its amounts are typed again, from what it plans now.")
            .ClosePanel()
            .Raise(UiEvents.BudgetChanged)
            .NoContent(context);
    }
}
