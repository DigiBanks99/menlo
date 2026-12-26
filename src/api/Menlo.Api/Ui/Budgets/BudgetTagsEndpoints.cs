using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Ui.Components;
using Microsoft.AspNetCore.Mvc;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// Renaming a beneficiary tag in the side rail's "Who it is for" section. A tag belongs to the household and not to a
/// year, so a rename is saved at once, also while the member works on a proposal. Each address carries the page's state,
/// which the row's link keeps.
/// </summary>
internal static class BudgetTagsEndpoints
{
    public static RouteGroupBuilder MapBudgetTagPages(this RouteGroupBuilder budgets)
    {
        budgets.MapGet("beneficiary-tags/{tagId:guid}", Row);
        budgets.MapGet("beneficiary-tags/{tagId:guid}/edit", EditForm);
        budgets.MapPut("beneficiary-tags/{tagId:guid}", Rename);

        return budgets;
    }

    private static async Task<IResult> Row(
        Guid tagId,
        HttpContext context,
        [FromServices] BeneficiaryTagHandlers handlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken) =>
        await handlers.GetAsync(tagId, cancellationToken) is { } tag
            ? Render.Fragment<BudgetWhoRow>(BudgetWhoChoice.ForTag(QueryOf(context, time), tag))
            : Gone(context, tagId);

    private static async Task<IResult> EditForm(
        Guid tagId,
        HttpContext context,
        [FromServices] BeneficiaryTagHandlers handlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken) =>
        await handlers.GetAsync(tagId, cancellationToken) is { } tag
            ? Render.Fragment<BudgetTagEditForm>(BudgetTagEditFormModel.For(QueryOf(context, time), tag))
            : Gone(context, tagId);

    private static async Task<IResult> Rename(
        Guid tagId,
        HttpContext context,
        [FromServices] BeneficiaryTagHandlers handlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        string name = form["name"].ToString();

        Result<BeneficiaryTagDto, BudgetError> renamed = await handlers.RenameAsync(tagId, name, cancellationToken);
        if (renamed.IsSuccess)
        {
            return new HxResponse()
                .Toast($"Saved {renamed.Value.Name}.")
                .Raise(UiEvents.BudgetChanged)
                .NoContent(context);
        }

        return renamed.Error is BeneficiaryTagNotFoundError || await handlers.GetAsync(tagId, cancellationToken) is not { } current
            ? Gone(context, tagId)
            : Render.Invalid<BudgetTagEditForm>(
                BudgetTagEditFormModel.For(QueryOf(context, time), current, name, ErrorsFor(renamed.Error)));
    }

    private static BudgetQuery QueryOf(HttpContext context, TimeProvider time) =>
        BudgetQuery.From(context.Request, BudgetCalendar.CurrentMonth(time.GetUtcNow()).Year);

    // The tag has gone since the page loaded: say so and reload the frame, so the list catches up
    private static IResult Gone(HttpContext context, Guid tagId) =>
        new HxResponse()
            .Toast(new BeneficiaryTagNotFoundError(new BeneficiaryTagId(tagId)).Message, MnlTone.Error)
            .Raise(UiEvents.BudgetChanged)
            .NoContent(context);

    private static FormErrors ErrorsFor(BudgetError error) => error switch
    {
        InvalidBeneficiaryTagNameError or BeneficiaryTagNameTakenError => FormErrors.None.Add("name", error.Message),
        _ => FormErrors.None.AddForm(error.Message)
    };
}
