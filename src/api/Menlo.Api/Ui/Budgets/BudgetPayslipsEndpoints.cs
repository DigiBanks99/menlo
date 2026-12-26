using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget.Errors;
using Menlo.Ui.Components;
using Microsoft.AspNetCore.Mvc;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The payslips in the side rail's Year tools: add one, rename it in place and remove it. Every action calls the handler
/// behind the JSON endpoint and raises <see cref="UiEvents.BudgetChanged"/>, so the frame reloads its list. A proposal
/// can't hold a payslip, so each is refused while the member works on one.
/// </summary>
internal static class BudgetPayslipsEndpoints
{
    public static RouteGroupBuilder MapBudgetPayslipPages(this RouteGroupBuilder budgets)
    {
        budgets.MapPost("{year:int}/payslips", Add);
        budgets.MapGet("{year:int}/payslips/{payslipId:guid}", Row);
        budgets.MapGet("{year:int}/payslips/{payslipId:guid}/edit", EditForm);
        budgets.MapPut("{year:int}/payslips/{payslipId:guid}", Update);
        budgets.MapDelete("{year:int}/payslips/{payslipId:guid}", Remove);

        return budgets;
    }

    private static async Task<IResult> Add(
        int year,
        HttpContext context,
        [FromServices] PayslipHandlers handlers,
        [FromServices] BudgetHandlers budgetHandlers,
        [FromServices] MemberHandlers memberHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        BudgetDto? budget = await budgetHandlers.GetAsync(year, cancellationToken);
        if (budget is null)
        {
            return Gone(context, new BudgetNotFoundError(year));
        }

        string name = form["name"].ToString();
        string ownerText = form["ownerId"].ToString();
        string categoryText = form["categoryId"].ToString();

        BudgetWorkState work = await BudgetWork.StateAsync(context, year, proposalHandlers, cancellationToken);
        if (work.Lost)
        {
            return BudgetWork.Lost(context);
        }

        FormErrors errors = FormErrors.None;
        Guid? category = null;
        if (work.Proposal is { } working)
        {
            errors = errors.AddForm(BudgetWork.CantHold("Adding a payslip", working));
        }

        if (!Guid.TryParse(ownerText, out Guid owner))
        {
            errors = errors.Add("ownerId", "Choose whose payslip it is.");
        }

        if (Guid.TryParse(categoryText, out Guid chosen))
        {
            category = chosen;
        }
        else if (categoryText.Length > 0)
        {
            errors = errors.Add("categoryId", "Choose where its net pay goes.");
        }

        if (errors.IsValid)
        {
            Result<PayslipDto, BudgetError> added = await handlers.AddAsync(
                year, new CreatePayslipRequest(owner, name, category), cancellationToken);
            if (added.IsSuccess)
            {
                return Saved(context, $"Added {added.Value.Name}.");
            }

            if (added.Error is BudgetNotFoundError)
            {
                return Gone(context, added.Error);
            }

            errors = ErrorsFor(added.Error);
        }

        IReadOnlyList<PayslipLinesDto> payslips = await handlers.ListAsync(year, cancellationToken) ?? [];

        return Render.Invalid<BudgetPayslipAddForm>(
            BudgetPayslipAddFormModel
                .For(year, await memberHandlers.ListAsync(cancellationToken), budget.Categories, payslips.Count > 0, me: null)
                .With(name, ownerText, categoryText, errors));
    }

    private static async Task<IResult> Row(
        int year,
        Guid payslipId,
        HttpContext context,
        [FromServices] PayslipHandlers handlers,
        [FromServices] MemberHandlers memberHandlers,
        CancellationToken cancellationToken)
    {
        Result<PayslipDto, BudgetError> payslip = await handlers.GetAsync(year, payslipId, cancellationToken);

        return payslip.IsSuccess
            ? Render.Fragment<BudgetPayslipToolsRow>(BudgetPayslipToolsItem.For(
                year, payslip.Value.Id, payslip.Value.Name, payslip.Value.OwnerId, await memberHandlers.ListAsync(cancellationToken)))
            : Gone(context, payslip.Error);
    }

    private static async Task<IResult> EditForm(
        int year,
        Guid payslipId,
        HttpContext context,
        [FromServices] PayslipHandlers handlers,
        CancellationToken cancellationToken)
    {
        Result<PayslipDto, BudgetError> payslip = await handlers.GetAsync(year, payslipId, cancellationToken);

        return payslip.IsSuccess
            ? Render.Fragment<BudgetPayslipEditForm>(BudgetPayslipEditFormModel.For(year, payslip.Value))
            : Gone(context, payslip.Error);
    }

    private static async Task<IResult> Update(
        int year,
        Guid payslipId,
        HttpContext context,
        [FromServices] PayslipHandlers handlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        string name = form["name"].ToString();

        Result<PayslipDto, BudgetError> payslip = await handlers.GetAsync(year, payslipId, cancellationToken);
        if (payslip.IsFailure)
        {
            return Gone(context, payslip.Error);
        }

        BudgetWorkState work = await BudgetWork.StateAsync(context, year, proposalHandlers, cancellationToken);
        if (work.Lost)
        {
            return BudgetWork.Lost(context);
        }

        FormErrors errors;
        if (work.Proposal is { } working)
        {
            errors = FormErrors.None.AddForm(BudgetWork.CantHold("Renaming a payslip", working));
        }
        else
        {
            Result<PayslipDto, BudgetError> updated = await handlers.UpdateAsync(
                year, payslipId, new UpdatePayslipRequest(name), cancellationToken);
            if (updated.IsSuccess)
            {
                return Saved(context, $"Saved {updated.Value.Name}.");
            }

            errors = ErrorsFor(updated.Error);
        }

        return Render.Invalid<BudgetPayslipEditForm>(BudgetPayslipEditFormModel.For(year, payslip.Value, name, errors));
    }

    private static async Task<IResult> Remove(
        int year,
        Guid payslipId,
        HttpContext context,
        [FromServices] PayslipHandlers handlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        Result<PayslipDto, BudgetError> payslip = await handlers.GetAsync(year, payslipId, cancellationToken);
        if (payslip.IsFailure)
        {
            return Gone(context, payslip.Error);
        }

        BudgetWorkState work = await BudgetWork.StateAsync(context, year, proposalHandlers, cancellationToken);
        if (work.Lost)
        {
            return BudgetWork.Lost(context);
        }

        if (work.Proposal is { } working)
        {
            return Refused(context, BudgetWork.CantHold("Removing a payslip", working));
        }

        UnitResult<BudgetError> removed = await handlers.RemoveAsync(year, payslipId, cancellationToken);

        return removed.IsSuccess
            ? Saved(context, $"Removed {payslip.Value.Name}.")
            : Refused(context, removed.Error.Message);
    }

    private static IResult Saved(HttpContext context, string message) =>
        new HxResponse()
            .Toast(message)
            .Raise(UiEvents.BudgetChanged)
            .NoContent(context);

    private static IResult Refused(HttpContext context, string reason) =>
        new HxResponse()
            .Toast(reason, MnlTone.Error)
            .NoContent(context);

    // The payslip or budget has gone since the page loaded: say so and reload the frame, so the list catches up
    private static IResult Gone(HttpContext context, BudgetError error) =>
        new HxResponse()
            .Toast(error.Message, MnlTone.Error)
            .Raise(UiEvents.BudgetChanged)
            .NoContent(context);

    private static FormErrors ErrorsFor(BudgetError error) => error switch
    {
        InvalidPayslipNameError or PayslipNameTakenError => FormErrors.None.Add("name", error.Message),
        PayslipOwnerNotAMemberError => FormErrors.None.Add("ownerId", error.Message),
        CategoryNotFoundError or CategoryNotLowestLevelError => FormErrors.None.Add("categoryId", error.Message),
        _ => FormErrors.None.AddForm(error.Message)
    };
}
