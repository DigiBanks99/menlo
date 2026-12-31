using CSharpFunctionalExtensions;
using Menlo.Api.Auth.Policies;
using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Errors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Primitives;
using System.Globalization;
using static Menlo.Api.Ui.Budgets.BudgetResponses;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The hourly rate and the hours a payslip's pay is worked out from, on the payslip's page. A proposal can't hold them, so
/// a change is refused while the member works on one.
/// </summary>
internal static class BudgetHourlyEndpoints
{
    public static RouteGroupBuilder MapBudgetHourlyPages(this RouteGroupBuilder budgets)
    {
        RouteGroupBuilder hourly = budgets.MapGroup("{year:int}/payslips/{payslipId:guid}/hourly").RequireAuthorization(MenloPolicies.CanEditBudget);
        hourly.MapGet("edit", Form);
        hourly.MapPost("", SetUp);
        hourly.MapGet("rates/new", RateForm);
        hourly.MapPost("rates", TypeRate);
        hourly.MapPost("rates/{month:int}/remove", RemoveRate);
        hourly.MapGet("hours/fill", FillHours);
        hourly.MapPost("hours", SaveHours);

        return budgets;
    }

    private static async Task<IResult> Form(
        int year,
        Guid payslipId,
        HttpContext context,
        [FromServices] PayslipTaxHandlers handlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        Result<PayslipPayDto, BudgetError> pay = await handlers.GetAsync(year, payslipId, cancellationToken);
        if (pay.IsFailure)
        {
            return Gone(context, pay.Error);
        }

        BudgetHourlyInput input = pay.Value.Hourly is { } hourly
            ? BudgetHourlyInput.For(hourly)
            : BudgetHourlyInput.Blank(pay.Value, BudgetPayEndpoints.StartMonth(year, null, time));

        return Render.Fragment<BudgetHourlyPanel>(BudgetHourlyFormModel.For(year, pay.Value, input, FormErrors.None));
    }

    private static async Task<IResult> SetUp(
        int year,
        Guid payslipId,
        HttpContext context,
        [FromServices] PayslipTaxHandlers taxHandlers,
        [FromServices] PayslipHourlyHandlers handlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        BudgetHourlyInput input = BudgetHourlyInput.From(await context.Request.ReadFormAsync(cancellationToken));
        Result<PayslipPayDto, BudgetError> pay = await taxHandlers.GetAsync(year, payslipId, cancellationToken);
        if (pay.IsFailure)
        {
            return Gone(context, pay.Error);
        }

        BudgetWorkState work = await BudgetWork.StateAsync(context, year, proposalHandlers, cancellationToken);
        if (work.Lost)
        {
            return BudgetWork.Lost(context);
        }

        bool isNew = pay.Value.Hourly is null;
        (SetUpHourlyRequest? request, FormErrors errors) = input.Validate(asksRate: isNew);
        if (work.Proposal is { } working)
        {
            errors = errors.AddForm(BudgetWork.CantHold("Setting up an hourly rate", working));
        }
        else if (request is not null)
        {
            Result<Maybe<NetPayChangeDto>, BudgetError> set = await handlers.SetUpAsync(year, payslipId, request, cancellationToken);
            if (set.IsSuccess)
            {
                return Saved(
                    context,
                    $"{(isNew ? "Set up the hourly rate." : "Saved the line for the pay.")} {BudgetPayModel.NetPayText(year, set.Value.GetValueOrDefault())}");
            }

            errors = BudgetHourlyFormModel.ErrorsFor(set.Error);
        }

        return Render.Invalid<BudgetHourlyForm>(BudgetHourlyFormModel.For(year, pay.Value, input, errors));
    }

    private static async Task<IResult> RateForm(
        int year,
        Guid payslipId,
        HttpContext context,
        [FromServices] PayslipTaxHandlers handlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken,
        string? month = null,
        string? rate = null)
    {
        Result<(PayslipPayDto Pay, PayslipHourlyDto Hourly), BudgetError> found = await FindAsync(handlers, year, payslipId, cancellationToken);

        return found.IsSuccess
            ? Render.Fragment<BudgetTypePayPanel>(RateModel(
                year,
                found.Value.Pay,
                found.Value.Hourly,
                BudgetPayEndpoints.StartMonth(year, month, time).ToString(CultureInfo.InvariantCulture),
                rate ?? string.Empty,
                FormErrors.None))
            : Gone(context, found.Error);
    }

    private static async Task<IResult> TypeRate(
        int year,
        Guid payslipId,
        HttpContext context,
        [FromServices] PayslipTaxHandlers taxHandlers,
        [FromServices] PayslipHourlyHandlers handlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        Result<(PayslipPayDto Pay, PayslipHourlyDto Hourly), BudgetError> found = await FindAsync(taxHandlers, year, payslipId, cancellationToken);
        if (found.IsFailure)
        {
            return Gone(context, found.Error);
        }

        BudgetWorkState work = await BudgetWork.StateAsync(context, year, proposalHandlers, cancellationToken);
        if (work.Lost)
        {
            return BudgetWork.Lost(context);
        }

        (string month, string amount) = (form["month"].ToString(), form["rate"].ToString());
        FormErrors errors = FormErrors.None;
        HourlyRateDto? request = BudgetTypePayKind.Rate.Read(month, amount, errors) is var (from, rate) ? new HourlyRateDto(from, rate) : null;
        if (work.Proposal is { } working)
        {
            errors = errors.AddForm(BudgetWork.CantHold("Typing a real rate", working));
        }
        else if (request is not null)
        {
            Result<Maybe<NetPayChangeDto>, BudgetError> typed = await handlers.TypeRateAsync(year, payslipId, request, cancellationToken);
            if (typed.IsSuccess)
            {
                return Saved(
                    context,
                    $"Saved the rate of {BudgetPayModel.KnownMonth(year, request.Month)}. {BudgetPayModel.NetPayText(year, typed.Value.GetValueOrDefault())}");
            }

            errors = BudgetHourlyFormModel.ErrorsFor(typed.Error);
        }

        return Render.Invalid<BudgetTypePayForm>(RateModel(year, found.Value.Pay, found.Value.Hourly, month, amount, errors));
    }

    private static Task<IResult> RemoveRate(
        int year,
        Guid payslipId,
        int month,
        HttpContext context,
        [FromServices] PayslipHourlyHandlers handlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken) =>
        BudgetPackageEndpoints.ChangeAsync(
            year,
            context,
            proposalHandlers,
            "Removing a rate",
            $"Removed the rate of {BudgetPayModel.KnownMonth(year, month)}.",
            () => handlers.RemoveRateAsync(year, payslipId, month, cancellationToken),
            cancellationToken);

    // Puts one number in every open month of the form, and saves nothing
    private static async Task<IResult> FillHours(
        int year,
        Guid payslipId,
        HttpContext context,
        [FromServices] PayslipTaxHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<(PayslipPayDto Pay, PayslipHourlyDto Hourly), BudgetError> found = await FindAsync(handlers, year, payslipId, cancellationToken);
        if (found.IsFailure)
        {
            return Gone(context, found.Error);
        }

        IQueryCollection query = context.Request.Query;
        BudgetHoursInput input = BudgetHoursInput.From(field => query.TryGetValue(field, out StringValues value) ? value.ToString() : null);
        if (BudgetHoursText.Read(input.Every) is not { } every)
        {
            return Render.Invalid<BudgetHoursForm>(BudgetHoursFormModel.For(
                year, found.Value.Pay, found.Value.Hourly, input, FormErrors.None.Add("every", BudgetHoursText.Problem)));
        }

        new HxResponse().Toast($"Filled in {BudgetHoursText.Of(every)} hours for every open month. Save to keep them.").Apply(context.Response);
        BudgetHoursInput filled = input with { Months = [.. Enumerable.Repeat(BudgetHoursText.Of(every), PlanCalculator.MonthsInYear)] };

        return Render.Fragment<BudgetHoursForm>(BudgetHoursFormModel.For(year, found.Value.Pay, found.Value.Hourly, filled, FormErrors.None));
    }

    private static async Task<IResult> SaveHours(
        int year,
        Guid payslipId,
        HttpContext context,
        [FromServices] PayslipTaxHandlers taxHandlers,
        [FromServices] PayslipHourlyHandlers handlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        BudgetHoursInput input = BudgetHoursInput.From(field => form.TryGetValue(field, out StringValues value) ? value.ToString() : null);
        Result<(PayslipPayDto Pay, PayslipHourlyDto Hourly), BudgetError> found = await FindAsync(taxHandlers, year, payslipId, cancellationToken);
        if (found.IsFailure)
        {
            return Gone(context, found.Error);
        }

        BudgetWorkState work = await BudgetWork.StateAsync(context, year, proposalHandlers, cancellationToken);
        if (work.Lost)
        {
            return BudgetWork.Lost(context);
        }

        (IReadOnlyDictionary<int, decimal>? hours, FormErrors errors) = input.Validate(found.Value.Pay.FirstOpenMonth ?? PlanCalculator.MonthsInYear + 1);
        if (work.Proposal is { } working)
        {
            errors = errors.AddForm(BudgetWork.CantHold("Changing the hours", working));
        }
        else if (hours is not null)
        {
            Result<Maybe<NetPayChangeDto>, BudgetError> saved = await handlers.SaveHoursAsync(year, payslipId, hours, cancellationToken);
            if (saved.IsSuccess)
            {
                return Saved(context, $"Saved the hours. {BudgetPayModel.YearNetPayText(year, saved.Value.GetValueOrDefault())}");
            }

            errors = FormErrors.None.AddForm(saved.Error.Message);
        }

        return Render.Invalid<BudgetHoursForm>(BudgetHoursFormModel.For(year, found.Value.Pay, found.Value.Hourly, input, errors));
    }

    private static BudgetTypePayFormModel RateModel(int year, PayslipPayDto pay, PayslipHourlyDto hourly, string month, string amount, FormErrors errors) =>
        BudgetTypePayFormModel.For(
            year,
            pay,
            BudgetTypePayKind.Rate,
            BudgetHourlyFormModel.RatesUrl(year, pay.Payslip.Id),
            from => hourly.For(from)?.Amount,
            month,
            amount,
            errors);

    private static async Task<Result<(PayslipPayDto Pay, PayslipHourlyDto Hourly), BudgetError>> FindAsync(
        PayslipTaxHandlers handlers,
        int year,
        Guid payslipId,
        CancellationToken cancellationToken)
    {
        Result<PayslipPayDto, BudgetError> pay = await handlers.GetAsync(year, payslipId, cancellationToken);
        return pay.IsFailure ? pay.Error
            : pay.Value.Hourly is { } hourly ? (pay.Value, hourly)
            : new HourlyPayNotFoundError(new(payslipId));
    }
}
