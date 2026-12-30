using CSharpFunctionalExtensions;
using Menlo.Api.Auth;
using Menlo.Api.Auth.Policies;
using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget.Errors;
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
}
