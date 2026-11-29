using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Features;
using Menlo.Api.Receipts;
using Menlo.Api.Ui.Errors;
using Menlo.Api.Ui.Receipts;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Errors;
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

        return app;
    }

    private static async Task<IResult> Page(
        HttpContext context,
        BudgetHandlers handlers,
        ReceiptHandlers receiptHandlers,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        BudgetQuery query = BudgetQuery.From(context.Request, currentMonth.Year);

        BudgetDto? budget = await handlers.GetAsync(query.Year, cancellationToken);
        IReadOnlyList<int> years = await handlers.YearsAsync(cancellationToken);

        // The receipts are listed only while the Payments section is open to show them
        ReceiptListModel? receipts = query.Panel == BudgetRailSection.PaymentsKey
            ? ReceiptListModel.From(await receiptHandlers.ListAllAsync(cancellationToken))
            : null;

        return Render.Page<BudgetPage>(
            context,
            BudgetPageModel.Create(query, budget is not null, years, currentMonth, budget?.Categories, receipts, ReceiptsNav.CountOf(context)));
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

        Guid? parentId = null;
        FormErrors errors = FormErrors.None;
        if (parent.Length > 0)
        {
            if (Guid.TryParse(parent, out Guid parsed))
            {
                parentId = parsed;
            }
            else
            {
                errors.Add("parentId", "Choose one of the budget's categories, or none.");
            }
        }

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

    // A problem with the name or the parent shows by that field; anything else, such as a year with no budget, on the form
    private static FormErrors ErrorsFor(BudgetError error) => error switch
    {
        InvalidCategoryNameError or CategoryNameTakenError => FormErrors.None.Add("name", error.Message),
        CategoryTooDeepError or CategoryNotFoundError => FormErrors.None.Add("parentId", error.Message),
        _ => FormErrors.None.AddForm(error.Message)
    };
}
