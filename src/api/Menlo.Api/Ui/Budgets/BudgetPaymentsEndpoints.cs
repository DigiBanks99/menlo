using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Application.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Common.Abstractions;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;
using Microsoft.AspNetCore.Mvc;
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
        budgets.MapGet("{year:int}/lines/{lineId:guid}/months/{month:int}/payments/{paymentId:guid}", Row);
        budgets.MapGet("{year:int}/lines/{lineId:guid}/months/{month:int}/payments/{paymentId:guid}/change", ChangeForm);
        budgets.MapPost("{year:int}/lines/{lineId:guid}/months/{month:int}/payments/{paymentId:guid}", Change);
        budgets.MapDelete("{year:int}/payments/{paymentId:guid}", Remove);
        budgets.MapGet("{year:int}/categories/{categoryId:guid}/months/{month:int}/payments/{paymentId:guid}/splits/{splitId:guid}", CategoryRow);
        budgets.MapGet("{year:int}/categories/{categoryId:guid}/months/{month:int}/payments/{paymentId:guid}/splits/{splitId:guid}/sort", SortForm);
        budgets.MapPost("{year:int}/categories/{categoryId:guid}/months/{month:int}/payments/{paymentId:guid}/splits/{splitId:guid}/sort", Sort);

        return budgets;
    }

    private static async Task<IResult> Record(
        int year,
        Guid lineId,
        int month,
        HttpContext context,
        [FromServices] BudgetPaymentsLoader loader,
        [FromServices] PaymentHandlers handlers,
        [FromServices] HomeLoanPlanner planner,
        CancellationToken cancellationToken)
    {
        BudgetPaymentFormModel? form = await loader.ReadFormAsync(year, lineId, month, context, cancellationToken);
        if (form is null)
        {
            return Missing(context);
        }

        bool saveAnyway = context.Request.Form[BudgetPaymentFormModel.SaveAnyway] == "true";
        (RecordPaymentRequest? request, FormErrors errors) = form.ToRequest(saveAnyway);
        if (request is not null)
        {
            Result<PaymentDto, Error> recorded = await handlers.RecordAsync(year, request, cancellationToken);
            if (recorded.IsSuccess)
            {
                return new HxResponse().Toast(planner.AndRepayment("Payment recorded.")).Raise(UiEvents.BudgetChanged).NoContent(context);
            }

            if (recorded.Error is PossibleDuplicatePaymentError duplicate)
            {
                return Render.Invalid<BudgetPaymentForm>(form with { DuplicateWarning = await loader.DuplicateWarningAsync(duplicate, cancellationToken) });
            }

            errors = errors.AddForm(recorded.Error.Message);
        }

        return Render.Invalid<BudgetPaymentForm>(form with { Errors = errors });
    }

    // A recorded payment's row again, as Cancel puts it back
    private static async Task<IResult> Row(
        int year,
        Guid lineId,
        int month,
        Guid paymentId,
        HttpContext context,
        [FromServices] BudgetPaymentsLoader loader,
        CancellationToken cancellationToken)
    {
        BudgetPaymentItem? row = await loader.RowAsync(year, lineId, month, paymentId, ViewOf(context, new BudgetPaymentsTarget(lineId, month), year), cancellationToken);

        return row is null ? Missing(context) : Render.Fragment<BudgetPaymentRow>(row);
    }

    // The row opened for changing: the payment's form in its place
    private static async Task<IResult> ChangeForm(
        int year,
        Guid lineId,
        int month,
        Guid paymentId,
        HttpContext context,
        [FromServices] BudgetPaymentsLoader loader,
        CancellationToken cancellationToken)
    {
        BudgetPaymentFormModel? form = await loader.LoadChangeFormAsync(year, lineId, month, paymentId, cancellationToken);

        return form is null
            ? new HxResponse().Toast("That payment has gone. The page has been refreshed.", MnlTone.Error).Raise(UiEvents.BudgetChanged).NoContent(context)
            : Render.Fragment<BudgetPaymentEdit>(form);
    }

    private static async Task<IResult> Change(
        int year,
        Guid lineId,
        int month,
        Guid paymentId,
        HttpContext context,
        [FromServices] BudgetPaymentsLoader loader,
        [FromServices] PaymentHandlers handlers,
        [FromServices] HomeLoanPlanner planner,
        CancellationToken cancellationToken)
    {
        BudgetPaymentFormModel? form = await loader.ReadFormAsync(year, lineId, month, context, cancellationToken);
        if (form is null)
        {
            return Missing(context);
        }

        bool saveAnyway = context.Request.Form[BudgetPaymentFormModel.SaveAnyway] == "true";
        (RecordPaymentRequest? request, FormErrors errors) = form.ToRequest(saveAnyway);
        if (request is not null)
        {
            ChangePaymentRequest change = new(request.Kind, request.Date, request.Amount, request.MemberId, request.Note, request.Splits, saveAnyway);
            Result<PaymentDto, Error> changed = await handlers.ChangeAsync(year, paymentId, change, cancellationToken);
            if (changed.IsSuccess)
            {
                string message = request.Date.Year == year ? "Payment changed." : $"Payment moved to {request.Date.Year}.";

                return new HxResponse().Toast(planner.AndRepayment(message)).Raise(UiEvents.BudgetChanged).NoContent(context);
            }

            if (changed.Error is PossibleDuplicatePaymentError duplicate)
            {
                return Render.Invalid<BudgetPaymentForm>(form with { DuplicateWarning = await loader.DuplicateWarningAsync(duplicate, cancellationToken) });
            }

            errors = errors.AddForm(changed.Error.Message);
        }

        return Render.Invalid<BudgetPaymentForm>(form with { Errors = errors });
    }

    private static async Task<IResult> Remove(
        int year,
        Guid paymentId,
        HttpContext context,
        [FromServices] PaymentHandlers handlers,
        [FromServices] HomeLoanPlanner planner,
        CancellationToken cancellationToken)
    {
        UnitResult<Error> removed = await handlers.RemoveAsync(year, paymentId, cancellationToken);

        return removed.IsSuccess
            ? new HxResponse().Toast(planner.AndRepayment("Payment removed.")).Raise(UiEvents.BudgetChanged).NoContent(context)
            : new HxResponse().Toast(removed.Error.Message, MnlTone.Error).Raise(UiEvents.BudgetChanged).NoContent(context);
    }

    // An unsorted split's row under a category again, as Cancel puts it back
    private static async Task<IResult> CategoryRow(
        int year,
        Guid categoryId,
        int month,
        Guid paymentId,
        Guid splitId,
        HttpContext context,
        [FromServices] BudgetPaymentsLoader loader,
        CancellationToken cancellationToken)
    {
        BudgetPaymentItem? row = await loader.CategoryRowAsync(
            year, categoryId, month, paymentId, splitId, ViewOf(context, new BudgetPaymentsTarget(categoryId, month, true), year), cancellationToken);

        return row is null ? GoneSplit(context) : Render.Fragment<BudgetPaymentRow>(row);
    }

    // The row opened for sorting: the lines it can go on
    private static async Task<IResult> SortForm(
        int year,
        Guid categoryId,
        int month,
        Guid paymentId,
        Guid splitId,
        HttpContext context,
        [FromServices] BudgetPaymentsLoader loader,
        CancellationToken cancellationToken)
    {
        BudgetPaymentSortModel? form = await loader.LoadSortFormAsync(year, categoryId, month, paymentId, splitId, string.Empty, FormErrors.None, cancellationToken);

        return form is null ? GoneSplit(context) : Render.Fragment<BudgetPaymentSort>(form);
    }

    private static async Task<IResult> Sort(
        int year,
        Guid categoryId,
        int month,
        Guid paymentId,
        Guid splitId,
        HttpContext context,
        [FromServices] BudgetPaymentsLoader loader,
        [FromServices] PaymentHandlers handlers,
        [FromServices] HomeLoanPlanner planner,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        string line = form["line"].ToString();
        FormErrors errors = FormErrors.None;
        if (!Guid.TryParse(line, out Guid lineId))
        {
            errors.Add("line", "Choose the line to put it on.");
        }
        else
        {
            Result<PaymentDto, Error> sorted = await handlers.SortSplitAsync(year, paymentId, splitId, lineId, cancellationToken);
            if (sorted.IsSuccess)
            {
                return new HxResponse().Toast(planner.AndRepayment("Payment sorted.")).Raise(UiEvents.BudgetChanged).NoContent(context);
            }

            errors = errors.AddForm(sorted.Error.Message);
        }

        BudgetPaymentSortModel? again = await loader.LoadSortFormAsync(year, categoryId, month, paymentId, splitId, line, errors, cancellationToken);

        return again is null ? GoneSplit(context) : Render.Invalid<BudgetPaymentSort>(again);
    }

    // The form again with what changed applied: the kind, a note that matches an earlier payment, a split added or removed
    private static async Task<IResult> Refresh(
        int year,
        Guid lineId,
        int month,
        HttpContext context,
        [FromServices] BudgetPaymentsLoader loader,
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
        [FromServices] PaymentHandlers handlers,
        [FromServices] HomeLoanPlanner planner,
        CancellationToken cancellationToken)
    {
        Result<PaymentDto, Error> recorded = await handlers.RecordNothingThisMonthAsync(year, lineId, month, cancellationToken);

        return recorded.IsSuccess
            ? new HxResponse().Toast(planner.AndRepayment("Nothing recorded for the month.")).Raise(UiEvents.BudgetChanged).NoContent(context)
            : new HxResponse().Toast(recorded.Error.Message, MnlTone.Error).Raise(UiEvents.BudgetChanged).NoContent(context);
    }

    // The budget page a row is put back in, with everything that is open on it, or else the page with only its payments open
    private static string ViewOf(HttpContext context, BudgetPaymentsTarget target, int year) =>
        Uri.TryCreate(context.Request.Headers["HX-Current-URL"], UriKind.Absolute, out Uri? page) && page.AbsolutePath == BudgetQuery.Path
            ? page.PathAndQuery
            : (new BudgetQuery(year) { Pay = target.Value }).Url();

    private static IResult GoneSplit(HttpContext context) =>
        new HxResponse().Toast("That payment has gone or is sorted already. The page has been refreshed.", MnlTone.Error).Raise(UiEvents.BudgetChanged).NoContent(context);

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
    /// <summary>The row for a line or a category and month in a plan; null when it isn't in it.</summary>
    public async Task<BudgetPaymentsModel?> LoadAsync(BudgetQuery query, BudgetPaymentsTarget target, PlanDto? plan, CancellationToken cancellationToken)
    {
        if (plan is null)
        {
            return null;
        }

        IReadOnlyList<MemberDto> people = await members.ListAsync(cancellationToken);
        Dictionary<Guid, string> names = people.ToDictionary(member => member.Id, member => member.DisplayName);
        string title = $"Payments in {CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(target.Month)}";
        string closeUrl = (query with { Pay = null }).Url();

        if (target.IsCategory)
        {
            if (plan.Categories.FirstOrDefault(category => category.Id == target.Id) is not { } category)
            {
                return null;
            }

            Dictionary<Guid, string> lines = category.Lines.ToDictionary(line => line.Id, line => line.Name);
            IReadOnlyList<MonthPaymentDto> inCategory = (await payments.ListForCategoryAsync(query.Year, target.Id, target.Month, cancellationToken)).GetValueOrDefault() ?? [];

            return new BudgetPaymentsModel(
                query.Year,
                target.Id,
                true,
                target.Month,
                title,
                category.Name,
                [.. inCategory.Select(payment => BudgetPaymentItem.ForCategory(payment, names, lines, query.Year, target.Id, target.Month, query.Url()))],
                closeUrl,
                null,
                null);
        }

        if (LineOf(plan, target.Id) is not { } line)
        {
            return null;
        }

        IReadOnlyList<MonthPaymentDto> listed = (await payments.ListForLineAsync(query.Year, target.Id, target.Month, cancellationToken)).GetValueOrDefault() ?? [];

        BudgetPaymentFormModel form = await BlankAsync(query.Year, target, line, plan, people, cancellationToken);

        return new BudgetPaymentsModel(
            query.Year,
            target.Id,
            false,
            target.Month,
            title,
            line.Name,
            BudgetPaymentItem.From(listed, names, query.Year, target.Id, target.Month, query.Url()),
            closeUrl,
            listed.Count == 0 ? $"/budgets/{query.Year}/lines/{target.Id}/months/{target.Month}/nothing-this-month" : null,
            form);
    }

    /// <summary>A split's row under a category's month; null when it isn't there any more.</summary>
    public async Task<BudgetPaymentItem?> CategoryRowAsync(int year, Guid categoryId, int month, Guid paymentId, Guid splitId, string view, CancellationToken cancellationToken)
    {
        (MonthPaymentDto Split, Dictionary<Guid, string> Lines)? found = await FindSplitAsync(year, categoryId, month, paymentId, splitId, cancellationToken);
        if (found is null)
        {
            return null;
        }

        Dictionary<Guid, string> names = (await members.ListAsync(cancellationToken)).ToDictionary(member => member.Id, member => member.DisplayName);

        return BudgetPaymentItem.ForCategory(found.Value.Split, names, found.Value.Lines, year, categoryId, month, view);
    }

    /// <summary>The form that sorts an unsorted split; null when the split has gone or is sorted already.</summary>
    public async Task<BudgetPaymentSortModel?> LoadSortFormAsync(
        int year,
        Guid categoryId,
        int month,
        Guid paymentId,
        Guid splitId,
        string line,
        FormErrors errors,
        CancellationToken cancellationToken)
    {
        (MonthPaymentDto Split, Dictionary<Guid, string> Lines)? found = await FindSplitAsync(year, categoryId, month, paymentId, splitId, cancellationToken);
        if (found is not { } split || !split.Split.IsUnsorted)
        {
            return null;
        }

        PlanDto? plan = await plans.GetAsync(year, cancellationToken);
        PlanCategoryDto? category = plan?.Categories.FirstOrDefault(candidate => candidate.Id == categoryId);
        if (category is null)
        {
            return null;
        }

        // An expense payment or a refund goes on an expense line, an income payment on an income line
        bool income = split.Split.Kind == PaymentKind.IncomePayment;
        MnlOption[] options =
        [
            .. category.Lines
                .Where(candidate => candidate.ProposalId is null && (candidate.Direction == LineDirection.Income) == income)
                .Select(candidate => new MnlOption(candidate.Id.ToString(), candidate.Name))
        ];

        string url = BudgetPaymentItem.CategorySplitUrl(year, categoryId, month, split.Split);

        return new BudgetPaymentSortModel(
            $"{url}/sort",
            url,
            $"{split.Split.Date.ToString("d MMM", CultureInfo.InvariantCulture)} · {MoneyFormat.Rand(split.Split.SplitAmount)} unsorted on {category.Name}",
            options,
            line,
            errors);
    }

    // A split under a category's month and the names of the category's lines
    private async Task<(MonthPaymentDto Split, Dictionary<Guid, string> Lines)?> FindSplitAsync(
        int year,
        Guid categoryId,
        int month,
        Guid paymentId,
        Guid splitId,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<MonthPaymentDto> listed = (await payments.ListForCategoryAsync(year, categoryId, month, cancellationToken)).GetValueOrDefault() ?? [];
        if (listed.FirstOrDefault(payment => payment.PaymentId == paymentId && payment.SplitId == splitId) is not { } found)
        {
            return null;
        }

        PlanDto? plan = await plans.GetAsync(year, cancellationToken);
        Dictionary<Guid, string> lines = plan?.Categories.FirstOrDefault(category => category.Id == categoryId)?.Lines.ToDictionary(line => line.Id, line => line.Name) ?? [];

        return (found, lines);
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

        // A payment being changed is told apart by its ID, and a date in another year offers that year's lines
        Guid? paymentId = Guid.TryParse(form["payment-id"], out Guid id) ? id : null;
        int? dateYear = YearOf(form["date"].ToString());
        PlanDto targetPlan = paymentId is not null && dateYear is { } moved && moved != year
            ? await plans.GetAsync(moved, cancellationToken) ?? new PlanDto(moved, [])
            : plan;
        string given = form["date-year"].ToString();

        return new BudgetPaymentFormModel(
            year,
            month,
            FormUrl(year, lineId, month, paymentId is { } changing ? $"payments/{changing}" : "payments"),
            FormUrl(year, lineId, month, "payments/refresh"),
            form["kind"].ToString(),
            form["date"].ToString(),
            form["amount"].ToString(),
            form["member"].ToString(),
            form["member-picked"] == "true",
            form["note"].ToString(),
            splits,
            TargetsOf(targetPlan),
            [.. people.Select(member => new MnlOption(member.Id.ToString(), member.DisplayName))],
            FormErrors.None,
            null,
            paymentId,
            paymentId is { } cancelling ? FormUrl(year, lineId, month, $"payments/{cancelling}") : null,
            null,
            given.Length > 0 ? given : dateYear?.ToString(CultureInfo.InvariantCulture) ?? string.Empty);
    }

    /// <summary>A payment's form for changing it, filled in with the payment; null when the line or payment has gone, or it says Nothing this month.</summary>
    public async Task<BudgetPaymentFormModel?> LoadChangeFormAsync(int year, Guid lineId, int month, Guid paymentId, CancellationToken cancellationToken)
    {
        PlanDto? plan = await plans.GetAsync(year, cancellationToken);
        Result<PaymentDto, Error> found = await payments.GetAsync(year, paymentId, cancellationToken);
        if (plan is null || LineOf(plan, lineId) is null || found.IsFailure || found.Value.IsNothingThisMonth)
        {
            return null;
        }

        PaymentDto payment = found.Value;
        IReadOnlyList<MemberDto> people = await members.ListAsync(cancellationToken);
        bool several = payment.Splits.Count > 1;

        return new BudgetPaymentFormModel(
            year,
            month,
            FormUrl(year, lineId, month, $"payments/{paymentId}"),
            FormUrl(year, lineId, month, "payments/refresh"),
            payment.Kind.ToString(),
            payment.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            payment.Amount.ToString("0.00", CultureInfo.InvariantCulture),
            payment.MemberId.ToString(),
            true,
            payment.Note ?? string.Empty,
            [
                .. payment.Splits.Select(split => new BudgetPaymentSplitInput(
                    split.LineId is { } line ? BudgetPaymentTarget.LineValue(line) : BudgetPaymentTarget.CategoryValue(split.CategoryId ?? Guid.Empty),
                    several ? split.Amount.ToString("0.00", CultureInfo.InvariantCulture) : string.Empty))
            ],
            TargetsOf(plan),
            [.. people.Select(member => new MnlOption(member.Id.ToString(), member.DisplayName))],
            FormErrors.None,
            null,
            paymentId,
            FormUrl(year, lineId, month, $"payments/{paymentId}"),
            null,
            payment.Date.Year.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>A payment's row in a line's month; null when it isn't there any more.</summary>
    public async Task<BudgetPaymentItem?> RowAsync(int year, Guid lineId, int month, Guid paymentId, string view, CancellationToken cancellationToken)
    {
        IReadOnlyList<MonthPaymentDto> listed = (await payments.ListForLineAsync(year, lineId, month, cancellationToken)).GetValueOrDefault() ?? [];
        if (listed.FirstOrDefault(payment => payment.PaymentId == paymentId) is not { } found)
        {
            return null;
        }

        Dictionary<Guid, string> names = (await members.ListAsync(cancellationToken)).ToDictionary(member => member.Id, member => member.DisplayName);

        return BudgetPaymentItem.From(found, names, year, lineId, month, view);
    }

    /// <summary>The warning for a possible duplicate: what it matches, who recorded it and on which line.</summary>
    public async Task<string> DuplicateWarningAsync(PossibleDuplicatePaymentError duplicate, CancellationToken cancellationToken)
    {
        IReadOnlyList<MemberDto> people = await members.ListAsync(cancellationToken);
        string who = duplicate.RecordedBy is { } recorder && people.FirstOrDefault(member => member.Id == recorder.Value) is { } member
            ? member.DisplayName
            : "someone";
        PlanDto? plan = await plans.GetAsync(duplicate.Date.Year, cancellationToken);
        string? line = duplicate.LineId is { } lineId
            ? plan?.Categories.SelectMany(category => category.Lines).FirstOrDefault(candidate => candidate.Id == lineId.Value)?.Name
            : null;

        return $"A {MoneyFormat.Rand(duplicate.Amount)} payment on this date is already recorded by {who}, {(line is null ? "not yet on a line" : $"on {line}")}.";
    }

    private static int? YearOf(string date) =>
        DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly parsed) ? parsed.Year : null;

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

        // A date in another year empties the splits, to be picked again from that year's lines
        string dateYear = YearOf(form.Date)?.ToString(CultureInfo.InvariantCulture) ?? form.DateYear;
        if (changed == "date" && dateYear != form.DateYear)
        {
            splits = [new BudgetPaymentSplitInput(string.Empty, string.Empty)];
        }

        // A split on something that doesn't suit the kind is cleared, so only what suits is ever sent
        BudgetPaymentFormModel next = form with { MemberPicked = picked, Splits = splits, DateYear = dateYear, MatchedNote = changed == "note" ? form.MatchedNote : null };
        string[] suitable = [.. next.OptionsFor(splits[0]).Select(option => option.Value)];
        next = next with { Splits = [.. splits.Select(split => split.Target.Length == 0 || suitable.Contains(split.Target) ? split : split with { Target = string.Empty })] };

        // A receipt's line isn't matched from its note: the agent proposed its splits and the member places the rest
        bool matchesNote = next.Splits.Count == 1 && changed == "note" && form.Receipt is null;
        Guid[] lines = [.. ChosenIds(next, "line")];
        Guid[] categories = [.. ChosenIds(next, "category")];
        Result<PaymentDefaultsDto, Error> defaults = await payments.DefaultsAsync(
            form.Year,
            next.KindValue,
            lines,
            categories,
            matchesNote ? form.Note : null,
            cancellationToken);
        if (defaults.IsFailure)
        {
            return next;
        }

        if (matchesNote && defaults.Value.MatchedLineId is { } matched)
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
    internal static IReadOnlyList<BudgetPaymentTarget> TargetsOf(PlanDto plan)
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
