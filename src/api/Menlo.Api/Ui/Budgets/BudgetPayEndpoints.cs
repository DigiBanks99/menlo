using CSharpFunctionalExtensions;
using Menlo.Api.Auth.Policies;
using Menlo.Api.Budget;
using Menlo.Api.Ui.Errors;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget;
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
/// A payslip's page, and the known taxes its tax is worked out from. A proposal can't hold a known tax, so a change is
/// refused while the member works on one.
/// </summary>
internal static class BudgetPayEndpoints
{
    public static RouteGroupBuilder MapBudgetPayPages(this RouteGroupBuilder budgets)
    {
        budgets.MapGet("{year:int}/payslips/{payslipId:guid}/pay", Page).RequireAuthorization(MenloPolicies.CanViewBudget);
        budgets.MapGet("{year:int}/payslips/{payslipId:guid}/tax/new", AddForm).RequireAuthorization(MenloPolicies.CanEditBudget);
        budgets.MapPost("{year:int}/payslips/{payslipId:guid}/tax", Add).RequireAuthorization(MenloPolicies.CanEditBudget);
        budgets.MapPost("{year:int}/payslips/{payslipId:guid}/tax/{month:int}/remove", Remove).RequireAuthorization(MenloPolicies.CanEditBudget);

        return budgets;
    }

    private static async Task<IResult> Page(
        int year,
        Guid payslipId,
        HttpContext context,
        [FromServices] PayslipTaxHandlers handlers,
        [FromServices] MemberHandlers memberHandlers,
        [FromServices] IAuthorizationService authorization,
        CancellationToken cancellationToken,
        string? way = null,
        string? pay = null)
    {
        Result<PayslipPayDto, BudgetError> payslip = await handlers.GetAsync(year, payslipId, cancellationToken);
        if (payslip.IsFailure)
        {
            return Render.Page<NotFoundPage>(context, statusCode: StatusCodes.Status404NotFound);
        }

        AuthorizationResult edit = await authorization.AuthorizeAsync(context.User, MenloPolicies.CanEditBudget);

        return Render.Page<BudgetPayPage>(
            context,
            BudgetPayModel.For(year, payslip.Value, await memberHandlers.ListAsync(cancellationToken), way, pay, edit.Succeeded));
    }

    // The form starts with the last month that has begun, and what Menlo planned as taxable earnings in it
    private static async Task<IResult> AddForm(
        int year,
        Guid payslipId,
        HttpContext context,
        [FromServices] PayslipTaxHandlers handlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken,
        string? month = null)
    {
        Result<PayslipPayDto, BudgetError> pay = await handlers.GetAsync(year, payslipId, cancellationToken);
        if (pay.IsFailure)
        {
            return Gone(context, pay.Error);
        }

        int from = StartMonth(year, month, time);
        decimal? taxable = from == KnownTax.DecemberBefore
            ? await handlers.DecemberBeforeAsync(year, payslipId, cancellationToken)
            : pay.Value.Months[from - 1].TaxableIncome;

        return Render.Fragment<BudgetKnownTaxPanel>(BudgetKnownTaxFormModel.For(
            year,
            pay.Value,
            new BudgetKnownTaxInput(
                from.ToString(CultureInfo.InvariantCulture),
                string.Empty,
                MoneyFormat.Editable(taxable is < 0 ? 0m : taxable),
                string.Empty,
                string.Empty),
            FormErrors.None));
    }

    /// <summary>The month a form about a real payslip starts with: the one asked for, or else the last one that has begun.</summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="month">The month the address asks for.</param>
    /// <param name="time">The clock.</param>
    public static int StartMonth(int year, string? month, TimeProvider time)
    {
        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        return int.TryParse(month, NumberStyles.None, CultureInfo.InvariantCulture, out int chosen) && KnownTax.IsValidMonth(chosen) ? chosen
            : currentMonth.Year < year ? KnownTax.DecemberBefore
            : currentMonth.Year > year ? PlanCalculator.MonthsInYear
            : currentMonth.Month;
    }

    private static async Task<IResult> Add(
        int year,
        Guid payslipId,
        HttpContext context,
        [FromServices] PayslipTaxHandlers handlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        BudgetKnownTaxInput input = BudgetKnownTaxInput.From(await context.Request.ReadFormAsync(cancellationToken));
        Result<PayslipPayDto, BudgetError> pay = await handlers.GetAsync(year, payslipId, cancellationToken);
        if (pay.IsFailure)
        {
            return Gone(context, pay.Error);
        }

        BudgetWorkState work = await BudgetWork.StateAsync(context, year, proposalHandlers, cancellationToken);
        if (work.Lost)
        {
            return BudgetWork.Lost(context);
        }

        (SetKnownTaxRequest? request, FormErrors errors) = input.Validate(BudgetKnownTaxFormModel.AsksLine(pay.Value));
        if (work.Proposal is { } working)
        {
            errors = errors.AddForm(BudgetWork.CantHold("Adding a known tax", working));
        }
        else if (request is not null)
        {
            Result<Maybe<NetPayChangeDto>, BudgetError> set = await handlers.SetAsync(year, payslipId, request, cancellationToken);
            if (set.IsSuccess)
            {
                return Saved(
                    context,
                    $"Saved the tax of {BudgetPayModel.KnownMonth(year, request.Month)}. {BudgetPayModel.NetPayText(year, set.Value.GetValueOrDefault())}");
            }

            errors = errors.AddForm(set.Error.Message);
        }

        return Render.Invalid<BudgetKnownTaxForm>(BudgetKnownTaxFormModel.For(year, pay.Value, input, errors));
    }

    private static async Task<IResult> Remove(
        int year,
        Guid payslipId,
        int month,
        HttpContext context,
        [FromServices] PayslipTaxHandlers handlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        BudgetWorkState work = await BudgetWork.StateAsync(context, year, proposalHandlers, cancellationToken);
        if (work.Lost)
        {
            return BudgetWork.Lost(context);
        }

        if (work.Proposal is { } working)
        {
            return new HxResponse().Toast(BudgetWork.CantHold("Removing a known tax", working), MnlTone.Error).NoContent(context);
        }

        Result<Maybe<NetPayChangeDto>, BudgetError> removed = await handlers.RemoveAsync(year, payslipId, month, cancellationToken);

        return removed.IsSuccess
            ? Saved(
                context,
                $"Removed the tax of {BudgetPayModel.KnownMonth(year, month)}. {BudgetPayModel.NetPayText(year, removed.Value.GetValueOrDefault())}")
            : Gone(context, removed.Error);
    }
}
