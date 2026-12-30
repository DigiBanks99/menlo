using CSharpFunctionalExtensions;
using Menlo.Api.Auth.Policies;
using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Globalization;
using static Menlo.Api.Ui.Budgets.BudgetResponses;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The budget page's Adjust panel, opened from a line in a category's form: it lists the kinds of change a line takes
/// and holds each one's form. "From a month onwards" calls the same commit handler as the JSON endpoint, for the one
/// line. While the member works on a proposal, a change a proposal holds (from a month onwards, only in one month, every
/// year, in the same months every year, who pays or a rental share from a month,
/// an event amount, a conditional change, who pays or a rental share from a trigger's month) is staged into it instead, and one it can't hold is refused, so the plan never changes behind
/// the banner.
/// </summary>
internal static partial class BudgetAdjustEndpoints
{
    public static RouteGroupBuilder MapBudgetAdjustPages(this RouteGroupBuilder budgets)
    {
        budgets.MapGet("{year:int}/lines/{lineId:guid}/adjust", Panel);
        budgets.MapGet("{year:int}/lines/{lineId:guid}/adjust/from-month", FromMonthForm);
        budgets.MapPost("{year:int}/lines/{lineId:guid}/adjust/from-month", FromMonth);
        budgets.MapGet("{year:int}/lines/{lineId:guid}/adjust/payers", PayersForm);
        budgets.MapPost("{year:int}/lines/{lineId:guid}/adjust/payers", Payers);
        budgets.MapGet("{year:int}/lines/{lineId:guid}/adjust/rental-share", RentalShareForm);
        budgets.MapPost("{year:int}/lines/{lineId:guid}/adjust/rental-share", RentalShare);
        budgets.MapGet("{year:int}/lines/{lineId:guid}/adjust/one-month", OneMonthForm);
        budgets.MapPost("{year:int}/lines/{lineId:guid}/adjust/one-month", OneMonth);
        budgets.MapDelete("{year:int}/lines/{lineId:guid}/adjust/one-month/{month:int}", RemoveOverride);
        budgets.MapGet("{year:int}/lines/{lineId:guid}/adjust/yearly", YearlyForm);
        budgets.MapPost("{year:int}/lines/{lineId:guid}/adjust/yearly", Yearly);
        budgets.MapDelete("{year:int}/lines/{lineId:guid}/adjust/yearly/{changeId:guid}", RemoveYearly);
        budgets.MapGet("{year:int}/lines/{lineId:guid}/adjust/inflation", InflationForm).RequireAuthorization(MenloPolicies.CanEditBudget);
        budgets.MapPost("{year:int}/lines/{lineId:guid}/adjust/inflation", Inflation).RequireAuthorization(MenloPolicies.CanEditBudget);
        budgets.MapGet("{year:int}/lines/{lineId:guid}/adjust/seasonal", SeasonalForm);
        budgets.MapPost("{year:int}/lines/{lineId:guid}/adjust/seasonal", Seasonal);
        budgets.MapDelete("{year:int}/lines/{lineId:guid}/adjust/seasonal/{variationId:guid}", RemoveSeasonal);
        budgets.MapGet("{year:int}/lines/{lineId:guid}/adjust/conditional", ConditionalForm);
        budgets.MapPost("{year:int}/lines/{lineId:guid}/adjust/conditional", Conditional);
        budgets.MapDelete("{year:int}/lines/{lineId:guid}/adjust/conditional/{changeId:guid}", RemoveConditional);
        budgets.MapGet("{year:int}/lines/{lineId:guid}/adjust/triggered-payers", TriggeredPayersForm);
        budgets.MapPost("{year:int}/lines/{lineId:guid}/adjust/triggered-payers", TriggeredPayers);
        budgets.MapDelete("{year:int}/lines/{lineId:guid}/adjust/triggered-payers/{effectId:guid}", RemoveTriggeredPayers);
        budgets.MapGet("{year:int}/lines/{lineId:guid}/adjust/triggered-rental-share", TriggeredRentalShareForm);
        budgets.MapPost("{year:int}/lines/{lineId:guid}/adjust/triggered-rental-share", TriggeredRentalShare);
        budgets.MapDelete("{year:int}/lines/{lineId:guid}/adjust/triggered-rental-share/{effectId:guid}", RemoveTriggeredRentalShare);
        budgets.MapGet("{year:int}/lines/{lineId:guid}/adjust/percentage", PercentageForm);
        budgets.MapPost("{year:int}/lines/{lineId:guid}/adjust/percentage", Percentage);
        budgets.MapDelete("{year:int}/lines/{lineId:guid}/adjust/percentage", ClearPercentage);
        budgets.MapGet("{year:int}/lines/{lineId:guid}/adjust/event-amounts", EventAmountsForm);
        budgets.MapPost("{year:int}/lines/{lineId:guid}/adjust/event-amounts", EventAmount);
        budgets.MapDelete("{year:int}/lines/{lineId:guid}/adjust/event-amounts/{month:int}", RemoveEventAmount);

        return budgets;
    }

    private static async Task<IResult> Panel(
        int year,
        Guid lineId,
        HttpContext context,
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] IAuthorizationService authorization,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        AuthorizationResult edit = await authorization.AuthorizeAsync(context.User, MenloPolicies.CanEditBudget);
        return Render.Fragment<BudgetAdjustPanel>(BudgetAdjustPanelModel.For(year, line, edit.Succeeded));
    }

    private static async Task<IResult> FromMonthForm(
        int year,
        Guid lineId,
        HttpContext context,
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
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
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
        if (lost)
        {
            return BudgetWork.Lost(context);
        }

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

        if (errors.IsValid && working is not null)
        {
            Result<ProposalChangeDto, BudgetError> staged = await proposalHandlers.StageAsync(
                year,
                working.Id,
                new StageProposalChangeRequest(ProposalChangeKind.DatedChange, lineId, fromMonth, amount),
                cancellationToken);
            if (staged.IsSuccess)
            {
                return Staged(context, $"Staged {line.Name} from {BudgetPlanFormModel.MonthName(year, fromMonth)} into {working.Name}.");
            }

            if (staged.Error is BudgetNotFoundError or ProposalNotFoundError or LineNotFoundError)
            {
                return Gone(context, staged.Error);
            }

            errors = staged.Error is InvalidMonthError
                ? FormErrors.None.Add("fromMonth", staged.Error.Message)
                : FormErrors.None.AddForm(staged.Error.Message);
        }
        else if (errors.IsValid)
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

    private static async Task<IResult> PercentageForm(
        int year,
        Guid lineId,
        HttpContext context,
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] BudgetLineHandlers lineHandlers,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        // Asked again as the person types or chooses: what is in the form so far gives the preview
        IQueryCollection query = context.Request.Query;
        bool refresh = query.ContainsKey("refresh");
        string? rate = refresh ? query["rate"].ToString() : null;
        string? chosen = refresh ? query["base"].ToString() : null;

        Result<PercentageFormDto, BudgetError> read = await lineHandlers.PercentageFormAsync(year, lineId, DraftOf(rate, chosen), cancellationToken, working?.Id);
        return read.IsFailure
            ? Gone(context, read.Error)
            : Render.Fragment<BudgetAdjustPercentageForm>(BudgetAdjustPercentageFormModel.For(year, line, read.Value, rate, chosen));
    }

    private static async Task<IResult> Percentage(
        int year,
        Guid lineId,
        HttpContext context,
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] BudgetLineHandlers lineHandlers,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
        if (lost)
        {
            return BudgetWork.Lost(context);
        }

        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        string rateText = form["rate"].ToString();
        string baseText = form["base"].ToString();
        FormErrors errors = FormErrors.None;

        // The domain refuses a rate outside 0 to 100 or with more than four decimals; here only what isn't a number is
        bool rateOk = MoneyFormat.TryParse(rateText, out decimal rate);
        if (!rateOk)
        {
            errors = errors.Add("rate", "Enter a percentage from 0 to 100, such as 10 or 32.8002.");
        }

        (Guid? baseLine, Guid? basePayslip) = BudgetAdjustPercentageFormModel.ParseKey(baseText);
        if (baseLine is null && basePayslip is null)
        {
            errors = errors.Add("base", "Choose a payslip's gross pay or a line to follow.");
        }

        if (errors.IsValid && working is not null)
        {
            Result<ProposalChangeDto, BudgetError> staged = await proposalHandlers.StageAsync(
                year,
                working.Id,
                new StageProposalChangeRequest(ProposalChangeKind.PercentageChange, lineId, Percentage: new PercentageValue(rate, baseLine, basePayslip)),
                cancellationToken);
            if (staged.IsSuccess)
            {
                return Staged(context, $"Staged {line.Name} as {BudgetPercentageText.Of(staged.Value.Percentage!)} into {working.Name}.");
            }

            if (staged.Error is BudgetNotFoundError or ProposalNotFoundError || staged.Error is LineNotFoundError gone && gone.LineId.Value == lineId)
            {
                return Gone(context, staged.Error);
            }

            errors = PercentageErrors(errors, staged.Error);
        }
        else if (errors.IsValid)
        {
            Result<LineDto, BudgetError> set = await lineHandlers.EditLineAsync(
                year,
                lineId,
                new EditLineRequest(Percentage: new PercentageValue(rate, baseLine, basePayslip)),
                cancellationToken);
            if (set.IsSuccess)
            {
                return new HxResponse()
                    .Toast($"{line.Name} is now {BudgetPercentageText.Of(set.Value.Percentage!)}.")
                    .ClosePanel()
                    .Raise(UiEvents.BudgetChanged)
                    .NoContent(context);
            }

            if (set.Error is BudgetNotFoundError || set.Error is LineNotFoundError missing && missing.LineId.Value == lineId)
            {
                return Gone(context, set.Error);
            }

            errors = PercentageErrors(errors, set.Error);
        }

        Result<PercentageFormDto, BudgetError> read = await lineHandlers.PercentageFormAsync(year, lineId, null, cancellationToken, working?.Id);
        return read.IsFailure
            ? Gone(context, read.Error)
            : Render.Invalid<BudgetAdjustPercentageForm>(BudgetAdjustPercentageFormModel.For(year, line, read.Value, rateText, baseText, errors));
    }

    // A refused percentage, on the field it is about
    private static FormErrors PercentageErrors(FormErrors errors, BudgetError error) => error switch
    {
        InvalidPercentageError => errors.Add("rate", error.Message),
        LineNotFoundError or PayslipNotFoundError => errors.Add("base", error.Message),
        _ => errors.AddForm(error.Message)
    };

    private static async Task<IResult> ClearPercentage(
        int year,
        Guid lineId,
        HttpContext context,
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] BudgetLineHandlers lineHandlers,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
        if (lost)
        {
            return BudgetWork.Lost(context);
        }

        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        if (working is not null)
        {
            return await ClearStagedPercentageAsync(context, year, line, working, proposalHandlers, lineHandlers, cancellationToken);
        }

        Result<LineDto, BudgetError> cleared = await lineHandlers.EditLineAsync(
            year,
            lineId,
            new EditLineRequest(Percentage: new PercentageValue(null, Clears: true)),
            cancellationToken);
        return cleared.IsSuccess
            ? new HxResponse()
                .Toast($"{line.Name} no longer follows another line. Its amounts are typed again, from what it plans now.")
                .ClosePanel()
                .Raise(UiEvents.BudgetChanged)
                .NoContent(context)
            : Gone(context, cleared.Error);
    }

    // A line the plan makes a percentage line is cleared in the proposal; one only the proposal does goes back to its own
    // amounts by taking the change out
    private static async Task<IResult> ClearStagedPercentageAsync(
        HttpContext context,
        int year,
        PlanLineDto line,
        ProposalDto working,
        BudgetProposalHandlers proposalHandlers,
        BudgetLineHandlers lineHandlers,
        CancellationToken cancellationToken)
    {
        LineDto? stored = await lineHandlers.GetLineAsync(year, line.Id, cancellationToken);
        ProposalChangeDto? staged = working.Changes?.FirstOrDefault(c => c.Kind == ProposalChangeKind.PercentageChange && c.LineId == line.Id);
        if (stored?.Percentage is null && staged is not null)
        {
            UnitResult<BudgetError> takenOut = await proposalHandlers.TakeOutAsync(year, working.Id, staged.Id, cancellationToken);
            return takenOut.IsSuccess
                ? Staged(context, $"Took the percentage on {line.Name} out of {working.Name}.")
                : Gone(context, takenOut.Error);
        }

        Result<ProposalChangeDto, BudgetError> cleared = await proposalHandlers.StageAsync(
            year,
            working.Id,
            new StageProposalChangeRequest(ProposalChangeKind.PercentageChange, line.Id, Percentage: new PercentageValue(null, Clears: true)),
            cancellationToken);
        return cleared.IsSuccess
            ? Staged(context, $"Staged {line.Name} as no longer a percentage into {working.Name}. Its amounts are typed again, from what it plans now.")
            : Gone(context, cleared.Error);
    }

    // What the form holds so far as a percentage, or null while a rate or a base is still missing
    private static PercentageValue? DraftOf(string? rateText, string? baseText)
    {
        (Guid? baseLine, Guid? basePayslip) = BudgetAdjustPercentageFormModel.ParseKey(baseText);
        return rateText is not null && MoneyFormat.TryParse(rateText, out decimal rate) && (baseLine is not null || basePayslip is not null)
            ? new PercentageValue(rate, baseLine, basePayslip)
            : null;
    }

    private static async Task<IResult> PayersForm(
        int year,
        Guid lineId,
        HttpContext context,
        [FromServices] BudgetLineHandlers lineHandlers,
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] MemberHandlers memberHandlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        return Render.Fragment<BudgetAdjustPayersForm>(
            BudgetAdjustPayersFormModel.For(year, line, await lineHandlers.GetLineAsync(year, lineId, cancellationToken), await memberHandlers.ListAsync(cancellationToken), BudgetCalendar.CurrentMonth(time.GetUtcNow())));
    }

    private static async Task<IResult> Payers(
        int year,
        Guid lineId,
        HttpContext context,
        [FromServices] BudgetLineHandlers lineHandlers,
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] MemberHandlers memberHandlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
        if (lost)
        {
            return BudgetWork.Lost(context);
        }

        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        string fromText = form["fromMonth"].ToString();
        IReadOnlyList<BudgetLinePayerInput> rows = BudgetAdjustSplit.RowsFrom(form);
        FormErrors errors = FormErrors.None;

        // The handler refuses a frozen month; here only a value that isn't a month at all is refused
        bool monthOk = int.TryParse(fromText, NumberStyles.None, CultureInfo.InvariantCulture, out int fromMonth) && fromMonth is >= 1 and <= 12;
        if (!monthOk)
        {
            errors = errors.Add("fromMonth", "Choose a month from this month to December.");
        }

        (List<PayerDto> payers, string? payersProblem) = BudgetLineInput.PayersOf(rows);
        if (payersProblem is not null)
        {
            errors = errors.Add(BudgetAdjustSplit.PayersKey, payersProblem);
        }

        if (errors.IsValid && working is not null)
        {
            Result<ProposalChangeDto, BudgetError> staged = await proposalHandlers.StageAsync(
                year,
                working.Id,
                new StageProposalChangeRequest(ProposalChangeKind.PayersChange, lineId, fromMonth, Payers: payers),
                cancellationToken);
            if (staged.IsSuccess)
            {
                return Staged(context, $"Staged who pays for {line.Name} from {BudgetPlanFormModel.MonthName(year, fromMonth)} into {working.Name}.");
            }

            if (staged.Error is BudgetNotFoundError or ProposalNotFoundError or LineNotFoundError)
            {
                return Gone(context, staged.Error);
            }

            errors = PayersErrors(errors, staged.Error);
        }
        else if (errors.IsValid)
        {
            Result<PayersChangeDto, BudgetError> changed = await planHandlers.ChangePayersAsync(
                year,
                lineId,
                new PayersChangeRequest(fromMonth, payers),
                cancellationToken);
            if (changed.IsSuccess)
            {
                return new HxResponse()
                    .Toast($"Saved who pays for {line.Name} from {BudgetPlanFormModel.MonthName(year, fromMonth)}.")
                    .ClosePanel()
                    .Raise(UiEvents.BudgetChanged)
                    .NoContent(context);
            }

            if (changed.Error is BudgetNotFoundError or LineNotFoundError)
            {
                return Gone(context, changed.Error);
            }

            errors = PayersErrors(errors, changed.Error);
        }

        return Render.Invalid<BudgetAdjustPayersForm>(
            BudgetAdjustPayersFormModel.For(year, line, await lineHandlers.GetLineAsync(year, lineId, cancellationToken), await memberHandlers.ListAsync(cancellationToken), currentMonth, fromText, rows, errors));
    }

    // A refused split, on the field it is about
    private static FormErrors PayersErrors(FormErrors errors, BudgetError error) => error switch
    {
        PayerChangeMonthFrozenError or InvalidMonthError => errors.Add("fromMonth", error.Message),
        InvalidPayersError or PayerNotAMemberError => errors.Add(BudgetAdjustSplit.PayersKey, error.Message),
        _ => errors.AddForm(error.Message)
    };

    private static async Task<IResult> RentalShareForm(
        int year,
        Guid lineId,
        HttpContext context,
        [FromServices] BudgetLineHandlers lineHandlers,
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] RentalUnitHandlers rentalUnitHandlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        return Render.Fragment<BudgetAdjustRentalShareForm>(
            BudgetAdjustRentalShareFormModel.For(year, line, await lineHandlers.GetLineAsync(year, lineId, cancellationToken), await rentalUnitHandlers.ListAsync(cancellationToken), BudgetCalendar.CurrentMonth(time.GetUtcNow())));
    }

    private static async Task<IResult> RentalShare(
        int year,
        Guid lineId,
        HttpContext context,
        [FromServices] BudgetLineHandlers lineHandlers,
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] RentalUnitHandlers rentalUnitHandlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
        if (lost)
        {
            return BudgetWork.Lost(context);
        }

        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        string fromText = form["fromMonth"].ToString();
        string unitText = form["rentalUnitId"].ToString();
        string percentText = form["percent"].ToString().Trim();
        FormErrors errors = FormErrors.None;

        // The handler refuses a frozen month; here only a value that isn't a month at all is refused
        bool monthOk = int.TryParse(fromText, NumberStyles.None, CultureInfo.InvariantCulture, out int fromMonth) && fromMonth is >= 1 and <= 12;
        if (!monthOk)
        {
            errors = errors.Add("fromMonth", "Choose a month from this month to December.");
        }

        (Guid unitId, decimal percent, errors) = RentalShareOf(unitText, percentText, errors);

        if (errors.IsValid && working is not null)
        {
            Result<ProposalChangeDto, BudgetError> staged = await proposalHandlers.StageAsync(
                year,
                working.Id,
                new StageProposalChangeRequest(ProposalChangeKind.RentalShareChange, lineId, fromMonth, Percent: percent, RentalUnitId: unitId),
                cancellationToken);
            if (staged.IsSuccess)
            {
                return Staged(context, $"Staged the rental share of {line.Name} from {BudgetPlanFormModel.MonthName(year, fromMonth)} into {working.Name}.");
            }

            if (staged.Error is BudgetNotFoundError or ProposalNotFoundError or LineNotFoundError)
            {
                return Gone(context, staged.Error);
            }

            errors = RentalShareErrors(errors, staged.Error);
        }
        else if (errors.IsValid)
        {
            Result<RentalShareDto, BudgetError> set = await planHandlers.SetRentalShareAsync(
                year,
                lineId,
                new RentalShareRequest(unitId, percent, fromMonth),
                cancellationToken);
            if (set.IsSuccess)
            {
                return new HxResponse()
                    .Toast($"Saved the rental share of {line.Name} from {BudgetPlanFormModel.MonthName(year, fromMonth)}.")
                    .ClosePanel()
                    .Raise(UiEvents.BudgetChanged)
                    .NoContent(context);
            }

            if (set.Error is BudgetNotFoundError or LineNotFoundError)
            {
                return Gone(context, set.Error);
            }

            errors = RentalShareErrors(errors, set.Error);
        }

        return Render.Invalid<BudgetAdjustRentalShareForm>(
            BudgetAdjustRentalShareFormModel.For(year, line, await lineHandlers.GetLineAsync(year, lineId, cancellationToken), await rentalUnitHandlers.ListAsync(cancellationToken), currentMonth, fromText, unitText, percentText, errors));
    }

    private static (Guid UnitId, decimal Percent, FormErrors Errors) RentalShareOf(string unitText, string percentText, FormErrors errors)
    {
        if (!Guid.TryParse(unitText, out Guid unitId))
        {
            errors = errors.Add("rentalUnitId", "Choose the rental unit.");
        }

        if (!decimal.TryParse(percentText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal percent) || percent is < 0 or > 100)
        {
            errors = errors.Add("percent", "Enter a percentage from 0 to 100. Enter 0 to end the unit's share.");
        }

        return (unitId, percent, errors);
    }

    // A refused rental share, on the field it is about
    private static FormErrors RentalShareErrors(FormErrors errors, BudgetError error) => error switch
    {
        RentalShareMonthFrozenError or InvalidMonthError => errors.Add("fromMonth", error.Message),
        RentalUnitNotFoundError => errors.Add("rentalUnitId", error.Message),
        InvalidRentalShareError => errors.Add("percent", error.Message),
        _ => errors.AddForm(error.Message)
    };

    private static async Task<IResult> OneMonthForm(
        int year,
        Guid lineId,
        HttpContext context,
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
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
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
        if (lost)
        {
            return BudgetWork.Lost(context);
        }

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

        if (errors.IsValid && working is not null)
        {
            Result<ProposalChangeDto, BudgetError> staged = await proposalHandlers.StageAsync(
                year,
                working.Id,
                new StageProposalChangeRequest(ProposalChangeKind.Override, lineId, month, amount),
                cancellationToken);
            if (staged.IsSuccess)
            {
                return Staged(context, $"Staged {line.Name} for {BudgetPlanFormModel.MonthName(year, month)} only into {working.Name}.");
            }

            if (staged.Error is BudgetNotFoundError or ProposalNotFoundError or LineNotFoundError)
            {
                return Gone(context, staged.Error);
            }

            errors = staged.Error is OverrideMonthFrozenError or InvalidMonthError
                ? FormErrors.None.Add("month", staged.Error.Message)
                : FormErrors.None.AddForm(staged.Error.Message);
        }
        else if (errors.IsValid)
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
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
        if (lost)
        {
            return BudgetWork.Lost(context);
        }

        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        if (working is not null)
        {
            return await RemoveInProposalAsync(
                context,
                year,
                line,
                working,
                new RemovedChangeDto(ProposalChangeKind.Override, month),
                $"the override on {line.Name} for {BudgetPlanFormModel.MonthName(year, month)}",
                proposalHandlers,
                cancellationToken);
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
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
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
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
        if (lost)
        {
            return BudgetWork.Lost(context);
        }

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

        if (errors.IsValid && working is not null)
        {
            Result<ProposalChangeDto, BudgetError> staged = await proposalHandlers.StageAsync(
                year,
                working.Id,
                new StageProposalChangeRequest(ProposalChangeKind.YearlyChange, lineId, fromMonth, amount, percent),
                cancellationToken);
            if (staged.IsSuccess)
            {
                return Staged(context, $"Staged a yearly change on {line.Name} from {BudgetPlanFormModel.MonthName(year, fromMonth)} into {working.Name}.");
            }

            if (staged.Error is BudgetNotFoundError or ProposalNotFoundError or LineNotFoundError)
            {
                return Gone(context, staged.Error);
            }

            errors = staged.Error is YearlyChangeMonthFrozenError
                ? FormErrors.None.Add("fromMonth", staged.Error.Message)
                : FormErrors.None.AddForm(staged.Error.Message);
        }
        else if (errors.IsValid)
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
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
        if (lost)
        {
            return BudgetWork.Lost(context);
        }

        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        if (working is not null)
        {
            return await RemoveInProposalAsync(
                context,
                year,
                line,
                working,
                new RemovedChangeDto(ProposalChangeKind.YearlyChange, Id: changeId),
                $"the yearly change on {line.Name}",
                proposalHandlers,
                cancellationToken);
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
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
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
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
        if (lost)
        {
            return BudgetWork.Lost(context);
        }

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

        if (errors.IsValid && working is not null)
        {
            Result<ProposalChangeDto, BudgetError> staged = await proposalHandlers.StageAsync(
                year,
                working.Id,
                new StageProposalChangeRequest(ProposalChangeKind.SeasonalVariation, lineId, Amount: amount, Percent: percent, Months: months),
                cancellationToken);
            if (staged.IsSuccess)
            {
                return Staged(context, $"Staged a seasonal variation on {line.Name} in {BudgetAdjustSeasonalFormModel.MonthList(months)} into {working.Name}.");
            }

            if (staged.Error is BudgetNotFoundError or ProposalNotFoundError or LineNotFoundError)
            {
                return Gone(context, staged.Error);
            }

            errors = staged.Error is SeasonalVariationMonthsFrozenError
                ? FormErrors.None.Add("months", staged.Error.Message)
                : FormErrors.None.AddForm(staged.Error.Message);
        }
        else if (errors.IsValid)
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
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
        if (lost)
        {
            return BudgetWork.Lost(context);
        }

        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        if (working is not null)
        {
            return await RemoveInProposalAsync(
                context,
                year,
                line,
                working,
                new RemovedChangeDto(ProposalChangeKind.SeasonalVariation, Id: variationId),
                $"the seasonal variation on {line.Name}",
                proposalHandlers,
                cancellationToken);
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
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        IReadOnlyList<TriggerDto> triggers = TriggersOf(plan);
        return Render.Fragment<BudgetAdjustConditionalForm>(
            BudgetAdjustConditionalFormModel.For(year, line, triggers, BudgetCalendar.CurrentMonth(time.GetUtcNow())));
    }

    private static async Task<IResult> Conditional(
        int year,
        Guid lineId,
        HttpContext context,
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] BudgetTriggerHandlers triggerHandlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
        if (lost)
        {
            return BudgetWork.Lost(context);
        }

        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        IReadOnlyList<TriggerDto> triggers = TriggersOf(plan);
        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        string triggerText = form["trigger"].ToString();
        string newName = form["newName"].ToString();
        string newMonthText = form["newMonth"].ToString();
        string kind = form["kind"].ToString();
        string valueText = form["value"].ToString();
        FormErrors errors = FormErrors.None;

        (bool isNew, Guid triggerId, int newMonth, errors) = TriggerOf(triggerText, newName, newMonthText, triggers, errors);
        (decimal? percent, decimal? amount, errors) = BudgetAdjustRate.Parse(kind, valueText, errors);

        // In a proposal the new trigger is staged with the change that follows it, below
        if (errors.IsValid && isNew && working is null)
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
                errors = ConditionalErrorsFor(trigger.Error);
            }
        }

        if (errors.IsValid && working is not null)
        {
            StageProposalChangeRequest Following(Guid? trigger) =>
                new(ProposalChangeKind.ConditionalChange, lineId, Amount: amount, Percent: percent, TriggerId: trigger);

            // One save holds both, so a refused change leaves no trigger behind
            Result<IReadOnlyList<ProposalChangeDto>, BudgetError> staged = await proposalHandlers.StageAllAsync(
                year,
                working.Id,
                isNew
                    ?
                    [
                        _ => new StageProposalChangeRequest(ProposalChangeKind.NewTrigger, Month: newMonth, Name: newName),
                        earlier => Following(earlier[0].TriggerId)
                    ]
                    : [_ => Following(triggerId)],
                cancellationToken);
            if (staged.IsSuccess)
            {
                string followed = triggers.FirstOrDefault(t => t.Id == triggerId)?.Name ?? newName.Trim();
                return Staged(context, $"Staged a change on {line.Name} once {followed} happens into {working.Name}.");
            }

            if (staged.Error is BudgetNotFoundError or ProposalNotFoundError or LineNotFoundError)
            {
                return Gone(context, staged.Error);
            }

            errors = ConditionalErrorsFor(staged.Error);
        }
        else if (errors.IsValid)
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

            errors = ConditionalErrorsFor(added.Error);
        }

        // A trigger made in the plan for a change that was then refused stays on offer, picked, so nothing is made twice
        IReadOnlyList<TriggerDto> current = isNew && triggerId != Guid.Empty
            ? await triggerHandlers.ListAsync(year, cancellationToken) ?? triggers
            : triggers;
        string picked = isNew && triggerId != Guid.Empty ? triggerId.ToString() : triggerText;

        return Render.Invalid<BudgetAdjustConditionalForm>(
            BudgetAdjustConditionalFormModel.For(year, line, current, currentMonth, picked, newName, newMonthText, kind, valueText, errors));
    }

    private static FormErrors ConditionalErrorsFor(BudgetError error) => error switch
    {
        TriggerNotFoundError => FormErrors.None.Add("trigger", error.Message),
        InvalidTriggerNameError => FormErrors.None.Add("newName", error.Message),
        TriggerMonthFrozenError or InvalidMonthError => FormErrors.None.Add("newMonth", error.Message),
        _ => FormErrors.None.AddForm(error.Message)
    };

    // The triggers as the page shows them: with those new or moved in the proposal being worked on
    private static IReadOnlyList<TriggerDto> TriggersOf(PlanDto? plan) => [.. (plan?.Triggers ?? []).Select(t => t.Trigger)];

    private static async Task<IResult> RemoveConditional(
        int year,
        Guid lineId,
        Guid changeId,
        HttpContext context,
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
        if (lost)
        {
            return BudgetWork.Lost(context);
        }

        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        if (working is not null)
        {
            return await RemoveInProposalAsync(
                context,
                year,
                line,
                working,
                new RemovedChangeDto(ProposalChangeKind.ConditionalChange, Id: changeId),
                $"the change on {line.Name} that follows a trigger",
                proposalHandlers,
                cancellationToken);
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
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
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
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
        if (lost)
        {
            return BudgetWork.Lost(context);
        }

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

        if (errors.IsValid && working is not null)
        {
            Result<ProposalChangeDto, BudgetError> staged = await proposalHandlers.StageAsync(
                year,
                working.Id,
                new StageProposalChangeRequest(ProposalChangeKind.EventAmount, lineId, month, amount),
                cancellationToken);
            if (staged.IsSuccess)
            {
                return Staged(context, $"Staged {line.Name} for {BudgetPlanFormModel.MonthName(year, month)} into {working.Name}.");
            }

            if (staged.Error is BudgetNotFoundError or ProposalNotFoundError or LineNotFoundError)
            {
                return Gone(context, staged.Error);
            }

            errors = staged.Error is EventAmountMonthFrozenError or InvalidMonthError
                ? FormErrors.None.Add("month", staged.Error.Message)
                : FormErrors.None.AddForm(staged.Error.Message);
        }
        else if (errors.IsValid)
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
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, PlanLineDto? line, ProposalDto? working, bool lost) = await FindAsync(context, year, lineId, planHandlers, proposalHandlers, cancellationToken);
        if (lost)
        {
            return BudgetWork.Lost(context);
        }

        if (line is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        if (working is not null)
        {
            return await RemoveInProposalAsync(
                context,
                year,
                line,
                working,
                new RemovedChangeDto(ProposalChangeKind.EventAmount, month),
                $"the event amount on {line.Name} for {BudgetPlanFormModel.MonthName(year, month)}",
                proposalHandlers,
                cancellationToken);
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

    // The line as the page shows it: while the member works on a proposal, the plan is previewed with it, so a line new
    // in the proposal can be adjusted too
    private static async Task<(PlanDto? Plan, PlanLineDto? Line, ProposalDto? Working, bool Lost)> FindAsync(
        HttpContext context,
        int year,
        Guid lineId,
        BudgetPlanHandlers planHandlers,
        BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        (PlanDto? plan, BudgetWorkState work) = await BudgetWork.PlanAsync(context, year, planHandlers, proposalHandlers, cancellationToken);
        PlanLineDto? line = plan?.Categories.SelectMany(category => category.Lines).FirstOrDefault(l => l.Id == lineId);
        return (plan, line, work.Proposal, work.Lost);
    }

    // Removes a change while a proposal is worked on: one the plan has is staged for removal, and one only the proposal
    // has is taken out of it, as there is nothing in the plan to remove
    private static async Task<IResult> RemoveInProposalAsync(
        HttpContext context,
        int year,
        PlanLineDto line,
        ProposalDto working,
        RemovedChangeDto removes,
        string what,
        BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        ProposalChangeDto? own = BudgetAdjustRemoval.IsInProposal(line, removes)
            ? working.Changes?.FirstOrDefault(c =>
                c.Kind == removes.Kind && c.LineId == line.Id && (removes.Id is { } id ? c.Id == id : c.Month == removes.Month))
            : null;
        if (own is not null)
        {
            UnitResult<BudgetError> takenOut = await proposalHandlers.TakeOutAsync(year, working.Id, own.Id, cancellationToken);
            return takenOut.IsSuccess
                ? Staged(context, $"Took {what} out of {working.Name}.")
                : Gone(context, takenOut.Error);
        }

        Result<ProposalChangeDto, BudgetError> staged = await proposalHandlers.StageAsync(
            year,
            working.Id,
            new StageProposalChangeRequest(ProposalChangeKind.Removal, line.Id, Removes: removes),
            cancellationToken);
        return staged.IsSuccess
            ? Staged(context, $"Staged removing {what} into {working.Name}.")
            : Gone(context, staged.Error);
    }

    // Staged into the proposal being worked on: say so, close the panel, and reload the frame, whose grid shows it
    private static IResult Staged(HttpContext context, string message) =>
        new HxResponse()
            .Toast(message)
            .ClosePanel()
            .Raise(UiEvents.BudgetChanged)
            .NoContent(context);
}
