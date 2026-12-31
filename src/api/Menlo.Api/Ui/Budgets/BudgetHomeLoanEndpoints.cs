using CSharpFunctionalExtensions;
using Menlo.Api.Auth;
using Menlo.Api.Auth.Policies;
using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Application.Budget;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Ui.Components;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The home loan's page: what is owed and the months of the year, or the form that sets the loan up. A change goes into the
/// plan, also while a member works on a proposal.
/// </summary>
internal static class BudgetHomeLoanEndpoints
{
    public static RouteGroupBuilder MapBudgetHomeLoanPages(this RouteGroupBuilder budgets)
    {
        budgets.MapGet("{year:int}/home-loan", Page).RequireAuthorization(MenloPolicies.CanViewBudget);
        budgets.MapPost("{year:int}/home-loan", SetUp).RequireAuthorization(MenloPolicies.CanEditBudget);
        budgets.MapPost("{year:int}/home-loan/remove", Remove).RequireAuthorization(MenloPolicies.CanEditBudget);
        budgets.MapGet("{year:int}/home-loan/withdrawals/new", NewWithdrawal).RequireAuthorization(MenloPolicies.CanEditBudget);
        budgets.MapPost("{year:int}/home-loan/withdrawals", AddWithdrawal).RequireAuthorization(MenloPolicies.CanEditBudget);
        budgets.MapPost("{year:int}/home-loan/withdrawals/{withdrawalId:guid}/remove", RemoveWithdrawal).RequireAuthorization(MenloPolicies.CanEditBudget);

        return budgets;
    }

    private static async Task<IResult> Page(
        int year,
        HttpContext context,
        [FromServices] BudgetHomeLoanHandlers handlers,
        [FromServices] IAuthorizationService authorization,
        CancellationToken cancellationToken)
    {
        if (await handlers.GetAsync(year, cancellationToken) is not { } page)
        {
            return Results.NotFound();
        }

        AuthorizationResult edit = await authorization.AuthorizeAsync(context.User, MenloPolicies.CanEditBudget);

        return Render.Page<BudgetHomeLoanPage>(
            context,
            BudgetHomeLoanPageModel.For(page, edit.Succeeded, UserSessionClaims.FindUserId(context.User)?.Value));
    }

    private static async Task<IResult> SetUp(
        int year,
        HttpContext context,
        [FromServices] BudgetHomeLoanHandlers handlers,
        CancellationToken cancellationToken)
    {
        BudgetHomeLoanInput input = BudgetHomeLoanInput.From(await context.Request.ReadFormAsync(cancellationToken));
        if (await handlers.GetAsync(year, cancellationToken) is not { } page)
        {
            return Results.NotFound();
        }

        if (page.Setup is not { } setup)
        {
            Flash.Set(context, new HomeLoanExistsError(year).Message, MnlTone.Error);
            return Navigate.To(context, BudgetLinks.HomeLoan(year));
        }

        (SetUpHomeLoanRequest? request, FormErrors errors) = input.Read();
        if (request is null)
        {
            return Render.Invalid<BudgetHomeLoanForm>(BudgetHomeLoanFormModel.For(year, setup, input, errors));
        }

        UnitResult<BudgetError> set = await handlers.SetUpAsync(year, request, cancellationToken);
        if (set.IsFailure)
        {
            return Render.Invalid<BudgetHomeLoanForm>(BudgetHomeLoanFormModel.For(
                year,
                setup,
                set.Error is CategoryNameTakenError && input.CategoryName is null ? input with { CategoryName = string.Empty } : input,
                BudgetHomeLoanFormModel.ErrorsFor(set.Error)));
        }

        Flash.Set(context, "The home loan is set up. Its interest and capital are planned.");

        return Navigate.To(context, BudgetLinks.HomeLoan(year));
    }

    private static async Task<IResult> Remove(
        int year,
        HttpContext context,
        [FromServices] BudgetHomeLoanHandlers handlers,
        CancellationToken cancellationToken)
    {
        UnitResult<BudgetError> removed = await handlers.RemoveAsync(year, cancellationToken);
        if (removed.IsFailure)
        {
            return new HxResponse().Toast(removed.Error.Message, MnlTone.Error).NoContent(context);
        }

        Flash.Set(context, "The home loan is removed. Its lines keep what they plan.");

        return Navigate.To(context, new BudgetQuery(year).Url());
    }

    private static async Task<IResult> NewWithdrawal(
        int year,
        HttpContext context,
        [FromServices] BudgetHomeLoanHandlers handlers,
        CancellationToken cancellationToken) =>
        (await handlers.GetAsync(year, cancellationToken))?.Loan?.WithdrawalDays is { } days
            ? Render.Fragment<BudgetHomeLoanWithdrawalPanel>(BudgetHomeLoanWithdrawalFormModel.Blank(year, days))
            : new HxResponse().Toast("The home loan can't have a withdrawal now. Reload the page to see why.", MnlTone.Error).NoContent(context);

    private static async Task<IResult> AddWithdrawal(
        int year,
        HttpContext context,
        [FromServices] BudgetHomeLoanHandlers handlers,
        [FromServices] HomeLoanPlanner planner,
        CancellationToken cancellationToken)
    {
        BudgetHomeLoanWithdrawalFormModel form = BudgetHomeLoanWithdrawalFormModel.From(year, await context.Request.ReadFormAsync(cancellationToken));
        ((DateOnly Date, Money Amount)? withdrawal, FormErrors errors) = form.Read();
        if (withdrawal is not { } drawn)
        {
            return Render.Invalid<BudgetHomeLoanWithdrawalForm>(form with { Errors = errors });
        }

        UnitResult<BudgetError> added = await handlers.AddWithdrawalAsync(year, drawn.Date, drawn.Amount, cancellationToken);
        if (added.IsFailure)
        {
            return Render.Invalid<BudgetHomeLoanWithdrawalForm>(form with { Errors = BudgetHomeLoanWithdrawalFormModel.ErrorsFor(added.Error) });
        }

        Flash.Set(context, planner.AndRepayment("Withdrawal added."));

        return Navigate.To(context, BudgetLinks.HomeLoan(year));
    }

    private static async Task<IResult> RemoveWithdrawal(
        int year,
        Guid withdrawalId,
        HttpContext context,
        [FromServices] BudgetHomeLoanHandlers handlers,
        [FromServices] HomeLoanPlanner planner,
        CancellationToken cancellationToken)
    {
        UnitResult<BudgetError> removed = await handlers.RemoveWithdrawalAsync(year, withdrawalId, cancellationToken);
        if (removed.IsSuccess)
        {
            Flash.Set(context, planner.AndRepayment("Withdrawal removed."));
        }
        else
        {
            Flash.Set(context, removed.Error.Message, MnlTone.Error);
        }

        return Navigate.To(context, BudgetLinks.HomeLoan(year));
    }
}
