using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Ui.Components;
using Microsoft.AspNetCore.Mvc;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The rental units in the side rail's Year tools: add one, and rename it in place. Every action calls the handler
/// behind the JSON endpoint and raises <see cref="UiEvents.BudgetChanged"/>, so the frame reloads its list.
/// </summary>
internal static class BudgetRentalUnitsEndpoints
{
    public static RouteGroupBuilder MapBudgetRentalUnitPages(this RouteGroupBuilder budgets)
    {
        budgets.MapPost("rental-units", Add);
        budgets.MapGet("rental-units/{rentalUnitId:guid}", Row);
        budgets.MapGet("rental-units/{rentalUnitId:guid}/edit", EditForm);
        budgets.MapPut("rental-units/{rentalUnitId:guid}", Update);

        return budgets;
    }

    private static async Task<IResult> Add(HttpContext context, [FromServices] RentalUnitHandlers handlers, CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        string name = form["name"].ToString();

        Result<RentalUnitDto, BudgetError> added = await handlers.CreateAsync(name, cancellationToken);
        if (added.IsSuccess)
        {
            return new HxResponse()
                .Toast($"Added {added.Value.Name}.")
                .Raise(UiEvents.BudgetChanged)
                .NoContent(context);
        }

        return Render.Invalid<BudgetRentalUnitAddForm>(BudgetRentalUnitAddFormModel.With(name, ErrorsFor(added.Error)));
    }

    private static async Task<IResult> Row(Guid rentalUnitId, HttpContext context, [FromServices] RentalUnitHandlers handlers, CancellationToken cancellationToken) =>
        await handlers.GetAsync(rentalUnitId, cancellationToken) is { } unit
            ? Render.Fragment<BudgetRentalUnitRow>(BudgetRentalUnitItem.For(unit))
            : Gone(context, rentalUnitId);

    private static async Task<IResult> EditForm(Guid rentalUnitId, HttpContext context, [FromServices] RentalUnitHandlers handlers, CancellationToken cancellationToken) =>
        await handlers.GetAsync(rentalUnitId, cancellationToken) is { } unit
            ? Render.Fragment<BudgetRentalUnitEditForm>(BudgetRentalUnitEditFormModel.For(unit))
            : Gone(context, rentalUnitId);

    private static async Task<IResult> Update(Guid rentalUnitId, HttpContext context, [FromServices] RentalUnitHandlers handlers, CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        string name = form["name"].ToString();

        Result<RentalUnitDto, BudgetError> updated = await handlers.UpdateAsync(rentalUnitId, name, cancellationToken);
        if (updated.IsSuccess)
        {
            return new HxResponse()
                .Toast($"Saved {updated.Value.Name}.")
                .Raise(UiEvents.BudgetChanged)
                .NoContent(context);
        }

        if (updated.Error is RentalUnitNotFoundError)
        {
            return Gone(context, rentalUnitId);
        }

        // The form shows what was typed, under the unit's own name as it stands
        RentalUnitDto? current = await handlers.GetAsync(rentalUnitId, cancellationToken);

        return current is null
            ? Gone(context, rentalUnitId)
            : Render.Invalid<BudgetRentalUnitEditForm>(BudgetRentalUnitEditFormModel.For(current, name, ErrorsFor(updated.Error)));
    }

    // The unit has gone since the page loaded: say so and reload the frame, so the list catches up
    private static IResult Gone(HttpContext context, Guid rentalUnitId) =>
        new HxResponse()
            .Toast(new RentalUnitNotFoundError(new RentalUnitId(rentalUnitId)).Message, MnlTone.Error)
            .Raise(UiEvents.BudgetChanged)
            .NoContent(context);

    private static FormErrors ErrorsFor(BudgetError error) => error switch
    {
        InvalidRentalUnitNameError or RentalUnitNameTakenError => FormErrors.None.Add("name", error.Message),
        _ => FormErrors.None.AddForm(error.Message)
    };
}
