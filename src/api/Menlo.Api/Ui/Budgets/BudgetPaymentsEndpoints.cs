using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Common.Abstractions;
using Menlo.Ui.Components;
using System.Globalization;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The payments row under a line in the budget grid: the form's refreshes (a new kind, a note, another split), the
/// payment itself and Nothing this month. They call the handlers behind the JSON endpoints, and a saved payment raises
/// <see cref="UiEvents.BudgetChanged"/> so the frame reloads with the row still open.
/// </summary>
internal static class BudgetPaymentsEndpoints
{
    public static RouteGroupBuilder MapBudgetPaymentPages(this RouteGroupBuilder budgets)
    {
        budgets.MapPost("{year:int}/lines/{lineId:guid}/months/{month:int}/payments", Record);
        budgets.MapPost("{year:int}/lines/{lineId:guid}/months/{month:int}/payments/refresh", Refresh);
        budgets.MapPost("{year:int}/lines/{lineId:guid}/months/{month:int}/nothing-this-month", NothingThisMonth);

        return budgets;
    }

    private static async Task<IResult> Record(
        int year,
        Guid lineId,
        int month,
        HttpContext context,
        BudgetPaymentsLoader loader,
        PaymentHandlers handlers,
        CancellationToken cancellationToken)
    {
        BudgetPaymentFormModel? form = await loader.ReadFormAsync(year, lineId, month, context, cancellationToken);
        if (form is null)
        {
            return Missing(context);
        }

        (RecordPaymentRequest? request, FormErrors errors) = form.ToRequest();
        if (request is not null)
        {
            Result<PaymentDto, Error> recorded = await handlers.RecordAsync(year, request, cancellationToken);
            if (recorded.IsSuccess)
            {
                return new HxResponse().Toast("Payment recorded.").Raise(UiEvents.BudgetChanged).NoContent(context);
            }

            errors = errors.AddForm(recorded.Error.Message);
        }

        return Render.Invalid<BudgetPaymentForm>(form with { Errors = errors });
    }

    // The form again with what changed applied: the kind, a note that matches an earlier payment, a split added or removed
    private static async Task<IResult> Refresh(
        int year,
        Guid lineId,
        int month,
        HttpContext context,
        BudgetPaymentsLoader loader,
        CancellationToken cancellationToken)
    {
        BudgetPaymentFormModel? form = await loader.ReadFormAsync(year, lineId, month, context, cancellationToken);
        if (form is null)
        {
            return Missing(context);
        }

        string changed = context.Request.Form[BudgetPaymentFormModel.Changed].ToString();

        return Render.Fragment<BudgetPaymentForm>(await loader.ApplyAsync(form, changed, cancellationToken));
    }

    private static async Task<IResult> NothingThisMonth(
        int year,
        Guid lineId,
        int month,
        HttpContext context,
        PaymentHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<PaymentDto, Error> recorded = await handlers.RecordNothingThisMonthAsync(year, lineId, month, cancellationToken);

        return recorded.IsSuccess
            ? new HxResponse().Toast("Nothing recorded for the month.").Raise(UiEvents.BudgetChanged).NoContent(context)
            : new HxResponse().Toast(recorded.Error.Message, MnlTone.Error).Raise(UiEvents.BudgetChanged).NoContent(context);
    }

    private static IResult Missing(HttpContext context) =>
        new HxResponse().Toast("That line has gone. The page has been refreshed.", MnlTone.Error).Raise(UiEvents.BudgetChanged).NoContent(context);
}

/// <summary>
/// Reads what the payments row shows and what its form offers, from the same handlers as the JSON endpoints.
/// </summary>
public sealed class BudgetPaymentsLoader(
    BudgetPlanHandlers plans,
    PaymentHandlers payments,
    MemberHandlers members,
    TimeProvider time)
{
    /// <summary>The row for a line and month in a plan; null when the line isn't in it.</summary>
    public async Task<BudgetPaymentsModel?> LoadAsync(BudgetQuery query, BudgetPaymentsTarget target, PlanDto? plan, CancellationToken cancellationToken)
    {
        if (plan is null || LineOf(plan, target.LineId) is not { } line)
        {
            return null;
        }

        IReadOnlyList<MemberDto> people = await members.ListAsync(cancellationToken);
        Dictionary<Guid, string> names = people.ToDictionary(member => member.Id, member => member.DisplayName);
        IReadOnlyList<MonthPaymentDto> listed = (await payments.ListForLineAsync(query.Year, target.LineId, target.Month, cancellationToken)).GetValueOrDefault() ?? [];

        BudgetPaymentFormModel form = await BlankAsync(query.Year, target, line, plan, people, cancellationToken);

        return new BudgetPaymentsModel(
            query.Year,
            target.LineId,
            target.Month,
            $"Payments in {CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(target.Month)}",
            line.Name,
            BudgetPaymentItem.From(listed, names),
            (query with { Pay = null }).Url(),
            listed.Count == 0 ? $"/budgets/{query.Year}/lines/{target.LineId}/months/{target.Month}/nothing-this-month" : null,
            form);
    }

    /// <summary>The form as it comes back from the browser; null when its line has gone.</summary>
    public async Task<BudgetPaymentFormModel?> ReadFormAsync(int year, Guid lineId, int month, HttpContext context, CancellationToken cancellationToken)
    {
        PlanDto? plan = await plans.GetAsync(year, cancellationToken);
        if (plan is null || LineOf(plan, lineId) is null)
        {
            return null;
        }

        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        string[] targets = [.. form["split-target"].Select(value => value ?? string.Empty)];
        string[] amounts = [.. form["split-amount"].Select(value => value ?? string.Empty)];
        List<BudgetPaymentSplitInput> splits =
        [
            .. targets.Select((target, index) => new BudgetPaymentSplitInput(target, index < amounts.Length ? amounts[index] : string.Empty))
        ];
        if (splits.Count == 0)
        {
            splits.Add(new BudgetPaymentSplitInput(BudgetPaymentTarget.LineValue(lineId), string.Empty));
        }

        IReadOnlyList<MemberDto> people = await members.ListAsync(cancellationToken);

        return new BudgetPaymentFormModel(
            year,
            month,
            FormUrl(year, lineId, month, "payments"),
            FormUrl(year, lineId, month, "payments/refresh"),
            form["kind"].ToString(),
            form["date"].ToString(),
            form["amount"].ToString(),
            form["member"].ToString(),
            form["member-picked"] == "true",
            form["note"].ToString(),
            splits,
            TargetsOf(plan),
            [.. people.Select(member => new MnlOption(member.Id.ToString(), member.DisplayName))],
            FormErrors.None);
    }

    /// <summary>Applies the change the member made to the form: what was changed is named by <paramref name="changed"/>.</summary>
    public async Task<BudgetPaymentFormModel> ApplyAsync(BudgetPaymentFormModel form, string changed, CancellationToken cancellationToken)
    {
        List<BudgetPaymentSplitInput> splits = [.. form.Splits];
        bool picked = form.MemberPicked || changed == "member";

        if (changed == "add-split")
        {
            splits.Add(new BudgetPaymentSplitInput(string.Empty, string.Empty));
        }
        else if (changed.StartsWith("remove-split-", StringComparison.Ordinal)
                 && int.TryParse(changed.AsSpan("remove-split-".Length), NumberStyles.None, CultureInfo.InvariantCulture, out int removed)
                 && splits.Count > 1
                 && removed >= 0 && removed < splits.Count)
        {
            splits.RemoveAt(removed);
        }

        // A split on something that doesn't suit the kind is cleared, so only what suits is ever sent
        BudgetPaymentFormModel next = form with { MemberPicked = picked, Splits = splits, MatchedNote = changed == "note" ? form.MatchedNote : null };
        string[] suitable = [.. next.OptionsFor(splits[0]).Select(option => option.Value)];
        next = next with { Splits = [.. splits.Select(split => split.Target.Length == 0 || suitable.Contains(split.Target) ? split : split with { Target = string.Empty })] };

        Guid[] lines = [.. ChosenIds(next, "line")];
        Guid[] categories = [.. ChosenIds(next, "category")];
        Result<PaymentDefaultsDto, Error> defaults = await payments.DefaultsAsync(
            form.Year,
            next.KindValue,
            lines,
            categories,
            next.Splits.Count == 1 && changed == "note" ? form.Note : null,
            cancellationToken);
        if (defaults.IsFailure)
        {
            return next;
        }

        if (next.Splits.Count == 1 && changed == "note" && defaults.Value.MatchedLineId is { } matched)
        {
            next = next with
            {
                Splits = [next.Splits[0] with { Target = BudgetPaymentTarget.LineValue(matched) }],
                MatchedNote = defaults.Value.MatchedNote
            };
            // The matched line may point to another member
            defaults = await payments.DefaultsAsync(form.Year, next.KindValue, [matched], [], null, cancellationToken);
            if (defaults.IsFailure)
            {
                return next;
            }
        }

        return picked ? next : next with { Member = defaults.Value.MemberId.ToString() };
    }

    private async Task<BudgetPaymentFormModel> BlankAsync(
        int year,
        BudgetPaymentsTarget target,
        PlanLineDto line,
        PlanDto plan,
        IReadOnlyList<MemberDto> people,
        CancellationToken cancellationToken)
    {
        PaymentKind kind = line.Direction == LineDirection.Income ? PaymentKind.IncomePayment : PaymentKind.ExpensePayment;
        DateOnly today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), BudgetCalendar.Zone).DateTime);
        DateOnly date = today.Year == year && today.Month == target.Month ? today : new DateOnly(year, target.Month, 1);
        Result<PaymentDefaultsDto, Error> defaults = await payments.DefaultsAsync(year, kind, [line.Id], [], null, cancellationToken);

        return new BudgetPaymentFormModel(
            year,
            target.Month,
            FormUrl(year, line.Id, target.Month, "payments"),
            FormUrl(year, line.Id, target.Month, "payments/refresh"),
            kind.ToString(),
            date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            string.Empty,
            defaults.IsSuccess ? defaults.Value.MemberId.ToString() : string.Empty,
            false,
            string.Empty,
            [new BudgetPaymentSplitInput(BudgetPaymentTarget.LineValue(line.Id), string.Empty)],
            TargetsOf(plan),
            [.. people.Select(member => new MnlOption(member.Id.ToString(), member.DisplayName))],
            FormErrors.None);
    }

    private static string FormUrl(int year, Guid lineId, int month, string tail) =>
        $"/budgets/{year}/lines/{lineId}/months/{month.ToString(CultureInfo.InvariantCulture)}/{tail}";

    private static IEnumerable<Guid> ChosenIds(BudgetPaymentFormModel form, string kind) =>
        form.Splits
            .Select(split => split.Target.Split(':', 2))
            .Where(parts => parts.Length == 2 && parts[0] == kind && Guid.TryParse(parts[1], out _))
            .Select(parts => Guid.Parse(parts[1]));

    private static PlanLineDto? LineOf(PlanDto plan, Guid lineId) =>
        plan.Categories.SelectMany(category => category.Lines).FirstOrDefault(line => line.Id == lineId && line.ProposalId is null);

    // Every line of the plan, and every lowest-level category, which an unsorted split can be on
    private static IReadOnlyList<BudgetPaymentTarget> TargetsOf(PlanDto plan)
    {
        HashSet<Guid> parents = [.. plan.Categories.Where(category => category.ParentId is not null).Select(category => category.ParentId!.Value)];
        List<BudgetPaymentTarget> targets = [];

        foreach (PlanCategoryDto category in plan.Categories)
        {
            IEnumerable<PlanLineDto> lines = category.Lines.Where(line => line.ProposalId is null).ToList();
            targets.AddRange(lines.Select(line => new BudgetPaymentTarget(
                BudgetPaymentTarget.LineValue(line.Id),
                $"{category.Name} · {line.Name}",
                line.Direction == LineDirection.Income,
                IsLine: true)));

            if (!parents.Contains(category.Id))
            {
                bool hasIncome = lines.Any(line => line.Direction == LineDirection.Income);
                bool hasExpense = lines.Any(line => line.Direction != LineDirection.Income);
                targets.Add(new BudgetPaymentTarget(
                    BudgetPaymentTarget.CategoryValue(category.Id),
                    category.Name,
                    hasIncome && !hasExpense,
                    IsLine: false,
                    AnyDirection: hasIncome == hasExpense));
            }
        }

        return targets;
    }
}
