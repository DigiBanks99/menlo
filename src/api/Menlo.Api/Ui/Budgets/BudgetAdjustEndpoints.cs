using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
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
        budgets.MapGet("{year:int}/lines/{lineId:guid}/adjust/one-month", OneMonthForm);
        budgets.MapPost("{year:int}/lines/{lineId:guid}/adjust/one-month", OneMonth);
        budgets.MapDelete("{year:int}/lines/{lineId:guid}/adjust/one-month/{month:int}", RemoveOverride);
        budgets.MapGet("{year:int}/lines/{lineId:guid}/adjust/yearly", YearlyForm);
        budgets.MapPost("{year:int}/lines/{lineId:guid}/adjust/yearly", Yearly);
        budgets.MapDelete("{year:int}/lines/{lineId:guid}/adjust/yearly/{changeId:guid}", RemoveYearly);
        budgets.MapGet("{year:int}/lines/{lineId:guid}/adjust/seasonal", SeasonalForm);
        budgets.MapPost("{year:int}/lines/{lineId:guid}/adjust/seasonal", Seasonal);
        budgets.MapDelete("{year:int}/lines/{lineId:guid}/adjust/seasonal/{variationId:guid}", RemoveSeasonal);
        budgets.MapGet("{year:int}/lines/{lineId:guid}/adjust/conditional", ConditionalForm);
        budgets.MapPost("{year:int}/lines/{lineId:guid}/adjust/conditional", Conditional);
        budgets.MapDelete("{year:int}/lines/{lineId:guid}/adjust/conditional/{changeId:guid}", RemoveConditional);
        budgets.MapGet("{year:int}/lines/{lineId:guid}/adjust/event-amounts", EventAmountsForm);
        budgets.MapPost("{year:int}/lines/{lineId:guid}/adjust/event-amounts", EventAmount);
        budgets.MapDelete("{year:int}/lines/{lineId:guid}/adjust/event-amounts/{month:int}", RemoveEventAmount);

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

        // The handler refuses a frozen month; here only a value that isn't a month at all is refused
        bool monthOk = int.TryParse(fromText, NumberStyles.None, CultureInfo.InvariantCulture, out int fromMonth) && fromMonth is >= 1 and <= 12;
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

            errors = committed.Error is CommitMonthFrozenError
                ? FormErrors.None.Add("fromMonth", committed.Error.Message)
                : FormErrors.None.AddForm(committed.Error.Message);
        }

        return Render.Invalid<BudgetAdjustFromForm>(BudgetAdjustFromFormModel.For(year, line, currentMonth, fromText, amountText, errors));
    }

    private static async Task<IResult> OneMonthForm(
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

        return Render.Fragment<BudgetAdjustOneMonthForm>(
            BudgetAdjustOneMonthFormModel.For(year, line, BudgetCalendar.CurrentMonth(time.GetUtcNow())));
    }

    private static async Task<IResult> OneMonth(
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
        string monthText = form["month"].ToString();
        string amountText = form["amount"].ToString();
        FormErrors errors = FormErrors.None;

        // The handler refuses a frozen month; here only a value that isn't a month at all is refused
        bool monthOk = int.TryParse(monthText, NumberStyles.None, CultureInfo.InvariantCulture, out int month) && month is >= 1 and <= 12;
        if (!monthOk)
        {
            errors = errors.Add("month", "Choose a month from this month to December.");
        }

        if (!MoneyFormat.TryParse(amountText, out decimal amount))
        {
            errors = errors.Add("amount", "Enter an amount in rand, such as 2 200.00.");
        }
        else if (amount < 0)
        {
            errors = errors.Add("amount", "An amount can't be below zero.");
        }

        if (errors.IsValid)
        {
            Result<OverrideDto, BudgetError> overridden = await planHandlers.OverrideAsync(
                year,
                lineId,
                month,
                new OverrideRequest(amount),
                cancellationToken);
            if (overridden.IsSuccess)
            {
                return new HxResponse()
                    .Toast($"Saved {line.Name} for {BudgetPlanFormModel.MonthName(year, month)} only.")
                    .ClosePanel()
                    .Raise(UiEvents.BudgetChanged)
                    .NoContent(context);
            }

            errors = overridden.Error is OverrideMonthFrozenError
                ? FormErrors.None.Add("month", overridden.Error.Message)
                : FormErrors.None.AddForm(overridden.Error.Message);
        }

        return Render.Invalid<BudgetAdjustOneMonthForm>(BudgetAdjustOneMonthFormModel.For(year, line, currentMonth, monthText, amountText, errors));
    }

    private static async Task<IResult> RemoveOverride(
        int year,
        Guid lineId,
        int month,
        HttpContext context,
        BudgetPlanHandlers planHandlers,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line) = await FindAsync(year, lineId, planHandlers, cancellationToken);
        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        UnitResult<BudgetError> removed = await planHandlers.RemoveOverrideAsync(year, lineId, month, cancellationToken);
        return removed.IsSuccess
            ? new HxResponse()
                .Toast($"Removed the override on {line.Name} for {BudgetPlanFormModel.MonthName(year, month)}.")
                .ClosePanel()
                .Raise(UiEvents.BudgetChanged)
                .NoContent(context)
            : Gone(context, removed.Error);
    }

    private static async Task<IResult> YearlyForm(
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

        return Render.Fragment<BudgetAdjustYearlyForm>(
            BudgetAdjustYearlyFormModel.For(year, line, BudgetCalendar.CurrentMonth(time.GetUtcNow())));
    }

    private static async Task<IResult> Yearly(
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
        string kind = form["kind"].ToString();
        string valueText = form["value"].ToString();
        FormErrors errors = FormErrors.None;

        // The handler refuses a frozen month; here only a value that isn't a month at all is refused
        bool monthOk = int.TryParse(fromText, NumberStyles.None, CultureInfo.InvariantCulture, out int fromMonth) && fromMonth is >= 1 and <= 12;
        if (!monthOk)
        {
            errors = errors.Add("fromMonth", "Choose a month from this month to December.");
        }

        (decimal? percent, decimal? amount, errors) = BudgetAdjustRate.Parse(kind, valueText, errors);

        if (errors.IsValid)
        {
            Result<YearlyChangeDto, BudgetError> added = await planHandlers.AddYearlyChangeAsync(
                year,
                lineId,
                new YearlyChangeRequest(fromMonth, percent, amount),
                cancellationToken);
            if (added.IsSuccess)
            {
                return new HxResponse()
                    .Toast($"Saved a yearly change on {line.Name} from {BudgetPlanFormModel.MonthName(year, fromMonth)}.")
                    .ClosePanel()
                    .Raise(UiEvents.BudgetChanged)
                    .NoContent(context);
            }

            errors = added.Error is YearlyChangeMonthFrozenError
                ? FormErrors.None.Add("fromMonth", added.Error.Message)
                : FormErrors.None.AddForm(added.Error.Message);
        }

        return Render.Invalid<BudgetAdjustYearlyForm>(
            BudgetAdjustYearlyFormModel.For(year, line, currentMonth, fromText, kind, valueText, errors));
    }

    private static async Task<IResult> RemoveYearly(
        int year,
        Guid lineId,
        Guid changeId,
        HttpContext context,
        BudgetPlanHandlers planHandlers,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line) = await FindAsync(year, lineId, planHandlers, cancellationToken);
        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        UnitResult<BudgetError> removed = await planHandlers.RemoveYearlyChangeAsync(year, lineId, changeId, cancellationToken);
        return removed.IsSuccess
            ? new HxResponse()
                .Toast($"Removed the yearly change on {line.Name}.")
                .ClosePanel()
                .Raise(UiEvents.BudgetChanged)
                .NoContent(context)
            : Gone(context, removed.Error);
    }

    private static async Task<IResult> SeasonalForm(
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

        return Render.Fragment<BudgetAdjustSeasonalForm>(
            BudgetAdjustSeasonalFormModel.For(year, line, BudgetCalendar.CurrentMonth(time.GetUtcNow())));
    }

    private static async Task<IResult> Seasonal(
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
        string[] monthTexts = [.. form["months"].Select(m => m ?? string.Empty)];
        string kind = form["kind"].ToString();
        string valueText = form["value"].ToString();
        FormErrors errors = FormErrors.None;

        // The handler refuses months that are all frozen, or one named twice; here only a value that isn't a month is
        List<int> months = [];
        foreach (string text in monthTexts)
        {
            if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int month) && month is >= 1 and <= 12)
            {
                months.Add(month);
            }
            else
            {
                errors = errors.Add("months", "Choose months from January to December.");
                break;
            }
        }

        if (monthTexts.Length == 0)
        {
            errors = errors.Add("months", "Choose at least one month.");
        }

        (decimal? percent, decimal? amount, errors) = BudgetAdjustRate.Parse(kind, valueText, errors);

        if (errors.IsValid)
        {
            Result<SeasonalVariationDto, BudgetError> added = await planHandlers.AddSeasonalVariationAsync(
                year,
                lineId,
                new SeasonalVariationRequest(months, percent, amount),
                cancellationToken);
            if (added.IsSuccess)
            {
                return new HxResponse()
                    .Toast($"Saved a seasonal variation on {line.Name} in {BudgetAdjustSeasonalFormModel.MonthList(months)}.")
                    .ClosePanel()
                    .Raise(UiEvents.BudgetChanged)
                    .NoContent(context);
            }

            errors = added.Error is SeasonalVariationMonthsFrozenError
                ? FormErrors.None.Add("months", added.Error.Message)
                : FormErrors.None.AddForm(added.Error.Message);
        }

        return Render.Invalid<BudgetAdjustSeasonalForm>(
            BudgetAdjustSeasonalFormModel.For(year, line, currentMonth, monthTexts, kind, valueText, errors));
    }

    private static async Task<IResult> RemoveSeasonal(
        int year,
        Guid lineId,
        Guid variationId,
        HttpContext context,
        BudgetPlanHandlers planHandlers,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line) = await FindAsync(year, lineId, planHandlers, cancellationToken);
        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        UnitResult<BudgetError> removed = await planHandlers.RemoveSeasonalVariationAsync(year, lineId, variationId, cancellationToken);
        return removed.IsSuccess
            ? new HxResponse()
                .Toast($"Removed the seasonal variation on {line.Name}.")
                .ClosePanel()
                .Raise(UiEvents.BudgetChanged)
                .NoContent(context)
            : Gone(context, removed.Error);
    }

    private static async Task<IResult> ConditionalForm(
        int year,
        Guid lineId,
        HttpContext context,
        BudgetPlanHandlers planHandlers,
        BudgetTriggerHandlers triggerHandlers,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line) = await FindAsync(year, lineId, planHandlers, cancellationToken);
        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        IReadOnlyList<TriggerDto> triggers = await triggerHandlers.ListAsync(year, cancellationToken) ?? [];
        return Render.Fragment<BudgetAdjustConditionalForm>(
            BudgetAdjustConditionalFormModel.For(year, line, triggers, BudgetCalendar.CurrentMonth(time.GetUtcNow())));
    }

    private static async Task<IResult> Conditional(
        int year,
        Guid lineId,
        HttpContext context,
        BudgetPlanHandlers planHandlers,
        BudgetTriggerHandlers triggerHandlers,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        (PlanDto? plan, PlanLineDto? line) = await FindAsync(year, lineId, planHandlers, cancellationToken);
        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        IReadOnlyList<TriggerDto> triggers = await triggerHandlers.ListAsync(year, cancellationToken) ?? [];
        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        string triggerText = form["trigger"].ToString();
        string newName = form["newName"].ToString();
        string newMonthText = form["newMonth"].ToString();
        string kind = form["kind"].ToString();
        string valueText = form["value"].ToString();
        FormErrors errors = FormErrors.None;

        // A new trigger is made only once everything else is fine, so a refused change leaves none behind
        bool isNew = triggerText == BudgetAdjustConditionalFormModel.NewTrigger;
        Guid triggerId = Guid.Empty;
        int newMonth = 0;
        if (isNew)
        {
            if (string.IsNullOrWhiteSpace(newName))
            {
                errors = errors.Add("newName", "Name the trigger, such as a new job.");
            }

            if (!int.TryParse(newMonthText, NumberStyles.None, CultureInfo.InvariantCulture, out newMonth) || newMonth is < 1 or > 12)
            {
                errors = errors.Add("newMonth", "Choose the month it is expected in.");
            }
        }
        else if (!Guid.TryParse(triggerText, out triggerId) || triggers.All(t => t.Id != triggerId))
        {
            errors = errors.Add("trigger", "Choose what has to happen, or add a new trigger.");
        }

        (decimal? percent, decimal? amount, errors) = BudgetAdjustRate.Parse(kind, valueText, errors);

        if (errors.IsValid && isNew)
        {
            Result<TriggerDto, BudgetError> trigger = await triggerHandlers.AddAsync(
                year,
                new AddTriggerRequest(newName, newMonth),
                cancellationToken);
            if (trigger.IsSuccess)
            {
                triggerId = trigger.Value.Id;
            }
            else
            {
                errors = trigger.Error switch
                {
                    InvalidTriggerNameError => errors.Add("newName", trigger.Error.Message),
                    TriggerMonthFrozenError or InvalidMonthError => errors.Add("newMonth", trigger.Error.Message),
                    _ => errors.AddForm(trigger.Error.Message)
                };
            }
        }

        if (errors.IsValid)
        {
            Result<ConditionalChangeDto, BudgetError> added = await planHandlers.AddConditionalChangeAsync(
                year,
                lineId,
                new ConditionalChangeRequest(triggerId, percent, amount),
                cancellationToken);
            if (added.IsSuccess)
            {
                string followed = triggers.FirstOrDefault(t => t.Id == triggerId)?.Name ?? newName.Trim();
                return new HxResponse()
                    .Toast($"Saved a change on {line.Name} once {followed} happens.")
                    .ClosePanel()
                    .Raise(UiEvents.BudgetChanged)
                    .NoContent(context);
            }

            errors = added.Error is TriggerNotFoundError
                ? FormErrors.None.Add("trigger", added.Error.Message)
                : FormErrors.None.AddForm(added.Error.Message);
        }

        // A trigger made for a change that was then refused stays on offer, picked, so nothing is made twice
        IReadOnlyList<TriggerDto> current = isNew && triggerId != Guid.Empty
            ? await triggerHandlers.ListAsync(year, cancellationToken) ?? triggers
            : triggers;
        string picked = isNew && triggerId != Guid.Empty ? triggerId.ToString() : triggerText;

        return Render.Invalid<BudgetAdjustConditionalForm>(
            BudgetAdjustConditionalFormModel.For(year, line, current, currentMonth, picked, newName, newMonthText, kind, valueText, errors));
    }

    private static async Task<IResult> RemoveConditional(
        int year,
        Guid lineId,
        Guid changeId,
        HttpContext context,
        BudgetPlanHandlers planHandlers,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line) = await FindAsync(year, lineId, planHandlers, cancellationToken);
        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        UnitResult<BudgetError> removed = await planHandlers.RemoveConditionalChangeAsync(year, lineId, changeId, cancellationToken);
        return removed.IsSuccess
            ? new HxResponse()
                .Toast($"Removed the change on {line.Name} that follows a trigger.")
                .ClosePanel()
                .Raise(UiEvents.BudgetChanged)
                .NoContent(context)
            : Gone(context, removed.Error);
    }

    private static async Task<IResult> EventAmountsForm(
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

        return line.LineType == LineType.Event
            ? Render.Fragment<BudgetAdjustEventAmountsForm>(
                BudgetAdjustEventAmountsFormModel.For(year, line, BudgetCalendar.CurrentMonth(time.GetUtcNow())))
            : Gone(context, new NotAnEventLineError(new LineId(lineId)));
    }

    private static async Task<IResult> EventAmount(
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
        string monthText = form["month"].ToString();
        string amountText = form["amount"].ToString();
        FormErrors errors = FormErrors.None;

        bool monthOk = int.TryParse(monthText, NumberStyles.None, CultureInfo.InvariantCulture, out int month) && month is >= 1 and <= 12;
        if (!monthOk)
        {
            errors = errors.Add("month", "Choose a month from this month to December.");
        }

        if (!MoneyFormat.TryParse(amountText, out decimal amount))
        {
            errors = errors.Add("amount", "Enter an amount in rand, such as 2 200.00.");
        }
        else if (amount < 0)
        {
            errors = errors.Add("amount", "An amount can't be below zero.");
        }

        if (errors.IsValid)
        {
            Result<EventAmountDto, BudgetError> set = await planHandlers.SetEventAmountAsync(
                year,
                lineId,
                month,
                new EventAmountRequest(amount),
                cancellationToken);
            if (set.IsSuccess)
            {
                return new HxResponse()
                    .Toast($"Saved {line.Name} for {BudgetPlanFormModel.MonthName(year, month)}.")
                    .ClosePanel()
                    .Raise(UiEvents.BudgetChanged)
                    .NoContent(context);
            }

            errors = set.Error is EventAmountMonthFrozenError
                ? FormErrors.None.Add("month", set.Error.Message)
                : FormErrors.None.AddForm(set.Error.Message);
        }

        return Render.Invalid<BudgetAdjustEventAmountsForm>(
            BudgetAdjustEventAmountsFormModel.For(year, line, currentMonth, monthText, amountText, errors));
    }

    private static async Task<IResult> RemoveEventAmount(
        int year,
        Guid lineId,
        int month,
        HttpContext context,
        BudgetPlanHandlers planHandlers,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line) = await FindAsync(year, lineId, planHandlers, cancellationToken);
        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        UnitResult<BudgetError> removed = await planHandlers.RemoveEventAmountAsync(year, lineId, month, cancellationToken);
        return removed.IsSuccess
            ? new HxResponse()
                .Toast($"Removed the event amount on {line.Name} for {BudgetPlanFormModel.MonthName(year, month)}.")
                .ClosePanel()
                .Raise(UiEvents.BudgetChanged)
                .NoContent(context)
            : Gone(context, removed.Error);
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
