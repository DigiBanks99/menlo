using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Features;
using Menlo.Api.Receipts;
using Menlo.Api.Ui.Errors;
using Menlo.Api.Ui.Receipts;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Ui.Components;
using System.Globalization;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The budget page: one calendar year's budget, or the offer to create it. Like the JSON endpoints, it answers 404
/// while <c>Features:Budget</c> is off, and every signed-in member may use it.
/// </summary>
internal static class BudgetsEndpoints
{
    public static IEndpointRouteBuilder MapBudgetPage(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder budgets = app.MapGroup(BudgetQuery.Path).RequireBudgetFeature();

        budgets.MapGet(string.Empty, Page);
        budgets.MapPost(string.Empty, Create);
        budgets.MapGet("{year:int}/categories/new", NewCategory);
        budgets.MapPost("{year:int}/categories", AddCategory);
        budgets.MapGet("{year:int}/categories/{categoryId:guid}/edit", EditCategory);
        budgets.MapPut("{year:int}/categories/{categoryId:guid}", UpdateCategory);
        budgets.MapDelete("{year:int}/categories/{categoryId:guid}", RemoveCategory);

        return app;
    }

    private static async Task<IResult> Page(
        HttpContext context,
        BudgetHandlers handlers,
        BudgetPlanHandlers planHandlers,
        ReceiptHandlers receiptHandlers,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        BudgetQuery query = BudgetQuery.From(context.Request, currentMonth.Year);

        BudgetDto? budget = await handlers.GetAsync(query.Year, cancellationToken);
        IReadOnlyList<int> years = await handlers.YearsAsync(cancellationToken);
        PlanDto? plan = budget is null ? null : await planHandlers.GetAsync(query.Year, cancellationToken);

        // The receipts are listed only while the Payments section is open to show them
        ReceiptListModel? receipts = query.Panel == BudgetRailSection.PaymentsKey
            ? ReceiptListModel.From(await receiptHandlers.ListAllAsync(cancellationToken))
            : null;

        return Render.Page<BudgetPage>(
            context,
            BudgetPageModel.Create(query, budget is not null, years, currentMonth, budget?.Categories, receipts, ReceiptsNav.CountOf(context), plan));
    }

    private static async Task<IResult> Create(HttpContext context, BudgetHandlers handlers, CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        if (!int.TryParse(form["year"], NumberStyles.None, CultureInfo.InvariantCulture, out int year))
        {
            return new HxResponse().Toast("Choose a year for the budget.", MnlTone.Error).NoContent(context);
        }

        Result<BudgetDto, BudgetError> created = await handlers.CreateAsync(year, cancellationToken);
        string url = new BudgetQuery(year).Url();

        if (created.IsSuccess)
        {
            Flash.Set(context, $"The {year} budget is ready.");
            return Navigate.To(context, url);
        }

        // Someone else made it first: show them the year's budget
        if (created.Error is BudgetYearTakenError)
        {
            Flash.Set(context, created.Error.Message, MnlTone.Info);
            return Navigate.To(context, url);
        }

        return new HxResponse().Toast(created.Error.Message, MnlTone.Error).NoContent(context);
    }

    // The form again, empty, with a top-level category chosen as the parent: the "add a subcategory" buttons ask for it
    private static async Task<IResult> NewCategory(int year, Guid? parentId, BudgetHandlers handlers, CancellationToken cancellationToken)
    {
        BudgetDto? budget = await handlers.GetAsync(year, cancellationToken);
        if (budget is null)
        {
            return Results.NotFound();
        }

        BudgetCategoryFormModel form = BudgetCategoryFormModel.Blank(year, budget.Categories);
        string parent = budget.Categories.Any(category => category.Id == parentId) ? parentId.ToString()! : string.Empty;

        return Render.Fragment<BudgetCategoryForm>(form.With(string.Empty, parent, FormErrors.None));
    }

    private static async Task<IResult> AddCategory(int year, HttpContext context, BudgetHandlers handlers, CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        string name = form["name"].ToString();
        string parent = form["parentId"].ToString();

        (Guid? parentId, FormErrors errors) = ParseParent(parent);

        if (errors.IsValid)
        {
            Result<CategoryDto, BudgetError> added = await handlers.AddCategoryAsync(year, name, parentId, cancellationToken);
            if (added.IsSuccess)
            {
                return new HxResponse()
                    .Toast($"Added {added.Value.Name}.")
                    .Raise(UiEvents.BudgetChanged)
                    .NoContent(context);
            }

            errors = ErrorsFor(added.Error);
        }

        BudgetDto? budget = await handlers.GetAsync(year, cancellationToken);
        return Render.Invalid<BudgetCategoryForm>(
            BudgetCategoryFormModel.Blank(year, budget?.Categories ?? []).With(name, parent, errors));
    }

    // The row menu's panel. A category that has gone since the page loaded (or a year with no budget) can't open
    // one: say so and reload the frame, so the row disappears.
    private static async Task<IResult> EditCategory(
        int year,
        Guid categoryId,
        HttpContext context,
        BudgetHandlers handlers,
        CancellationToken cancellationToken)
    {
        BudgetDto? budget = await handlers.GetAsync(year, cancellationToken);
        BudgetCategoryPanelModel? panel = budget is null ? null : BudgetCategoryPanelModel.For(year, budget.Categories, categoryId);

        return panel is null
            ? Gone(context, budget is null ? new BudgetNotFoundError(year) : new CategoryNotFoundError(new CategoryId(categoryId)))
            : Render.Fragment<BudgetCategoryPanel>(panel);
    }

    private static async Task<IResult> UpdateCategory(
        int year,
        Guid categoryId,
        HttpContext context,
        BudgetHandlers handlers,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        string name = form["name"].ToString();
        string parent = form["parentId"].ToString();

        (Guid? parentId, FormErrors errors) = ParseParent(parent);
        if (errors.IsValid)
        {
            Result<CategoryDto, BudgetError> updated = await handlers.UpdateCategoryAsync(year, categoryId, name, move: true, parentId, cancellationToken);
            if (updated.IsSuccess)
            {
                return new HxResponse()
                    .Toast($"Saved {updated.Value.Name}.")
                    .ClosePanel()
                    .Raise(UiEvents.BudgetChanged)
                    .NoContent(context);
            }

            // The category itself has gone: there is nothing left to edit
            if (updated.Error is BudgetNotFoundError
                || updated.Error is CategoryNotFoundError { CategoryId.Value: var missing } && missing == categoryId)
            {
                return Gone(context, updated.Error);
            }

            errors = ErrorsFor(updated.Error);
        }

        BudgetDto? budget = await handlers.GetAsync(year, cancellationToken);
        return Render.Invalid<BudgetCategoryEditForm>(
            BudgetCategoryEditFormModel.For(year, budget?.Categories ?? [], categoryId).With(name, parent, errors));
    }

    private static async Task<IResult> RemoveCategory(
        int year,
        Guid categoryId,
        HttpContext context,
        BudgetHandlers handlers,
        CancellationToken cancellationToken)
    {
        BudgetDto? budget = await handlers.GetAsync(year, cancellationToken);
        BudgetCategoryPanelModel? panel = budget is null ? null : BudgetCategoryPanelModel.For(year, budget.Categories, categoryId);
        if (panel is null)
        {
            return Gone(context, budget is null ? new BudgetNotFoundError(year) : new CategoryNotFoundError(new CategoryId(categoryId)));
        }

        UnitResult<BudgetError> removed = await handlers.RemoveCategoryAsync(year, categoryId, cancellationToken);
        if (removed.IsSuccess)
        {
            return new HxResponse()
                .Toast($"Removed {panel.Title}.")
                .ClosePanel()
                .Raise(UiEvents.BudgetChanged)
                .NoContent(context);
        }

        if (removed.Error is BudgetNotFoundError or CategoryNotFoundError)
        {
            return Gone(context, removed.Error);
        }

        return Render.Invalid<BudgetCategoryRemoveForm>(panel.Remove with { Error = removed.Error.Message });
    }

    // Nothing to show in the panel: say why, close it, and reload the frame so the page catches up
    private static IResult Gone(HttpContext context, BudgetError error) =>
        new HxResponse()
            .Toast(error.Message, MnlTone.Error)
            .ClosePanel()
            .Raise(UiEvents.BudgetChanged)
            .NoContent(context);

    private static (Guid? ParentId, FormErrors Errors) ParseParent(string parent)
    {
        if (parent.Length == 0)
        {
            return (null, FormErrors.None);
        }

        return Guid.TryParse(parent, out Guid parsed)
            ? (parsed, FormErrors.None)
            : (null, FormErrors.None.Add("parentId", "Choose one of the budget's categories, or none."));
    }

    // A problem with the name or the parent shows by that field; anything else, such as a year with no budget, on the form
    private static FormErrors ErrorsFor(BudgetError error) => error switch
    {
        InvalidCategoryNameError or CategoryNameTakenError => FormErrors.None.Add("name", error.Message),
        CategoryTooDeepError or CategoryNotFoundError or CategoryHasChildrenError or CategoryOwnParentError =>
            FormErrors.None.Add("parentId", error.Message),
        _ => FormErrors.None.AddForm(error.Message)
    };
}
