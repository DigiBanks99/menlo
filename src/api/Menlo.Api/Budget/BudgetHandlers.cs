using CSharpFunctionalExtensions;
using Menlo.Application.Budget;
using Menlo.Application.Budget.EntityConfigurations;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Budget;

/// <summary>
/// What can be done with the household's budgets. The JSON endpoints call these, and so will the budget page.
/// </summary>
public sealed class BudgetHandlers(IBudgetContext context, TimeProvider time, ILineUsage lineUsage, IGlobalVariables variables)
{
    /// <summary>
    /// Creates the budget for a calendar year.
    /// </summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The new budget, or why it can't be created: the year isn't a budget year, or it already has one.</returns>
    public async Task<Result<BudgetDto, BudgetError>> CreateAsync(int year, CancellationToken cancellationToken)
    {
        Result<BudgetAggregate, BudgetError> created = BudgetAggregate.Create(year);
        if (created.IsFailure)
        {
            return created.Error;
        }

        if (await context.Budgets.AnyAsync(budget => budget.Year == year, cancellationToken))
        {
            return new BudgetYearTakenError(year);
        }

        context.Budgets.Add(created.Value);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsTheYearTaken(exception))
        {
            // Someone else created the year's budget between the check and the save
            context.Budgets.Entry(created.Value).State = EntityState.Detached;
            return new BudgetYearTakenError(year);
        }

        return ToDto(created.Value);
    }

    /// <summary>
    /// Copies a year's budget to next year: the same categories, lines and payslips, each line with its baseline from
    /// December, from January, and all twelve months planned. The lines that follow inflation go up by the inflation that
    /// counts on 1 January. Overrides and actuals stay behind.
    /// The home loan starts with what is owed at the end of December, at the interest rates of the global variables.
    /// </summary>
    /// <param name="year">The calendar year to copy.</param>
    /// <param name="request">The checklist's answers, or <see langword="null"/> to take what the budget records: a
    /// trigger that has happened folds into the baseline, one still expected carries, every event line is kept, no
    /// line is dismissed and each line follows inflation or not as it did.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>Next year's budget, or why it can't be made: the year has no budget, next year isn't a budget year, a
    /// choice names a trigger or line the budget doesn't have, a chosen line can't follow inflation, or next year already has a budget. There is no merging into
    /// one.</returns>
    public async Task<Result<BudgetDto, BudgetError>> CopyToNextYearAsync(
        int year,
        CopyBudgetRequest? request,
        CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        Result<BudgetAggregate, BudgetError> copied = budget.CopyToNextYear(
            [.. (request?.Triggers ?? []).Select(t => new TriggerChoice(new TriggerId(t.Id), t.Realized))],
            BudgetCalendar.CurrentMonth(time.GetUtcNow()),
            [.. (request?.EventLines ?? []).Select(l => new EventLineChoice(new LineId(l.Id), l.Keep))],
            request?.DismissZeroLines ?? false,
            await InflationAsync(year + 1, cancellationToken),
            request?.InflationLines is { } followers ? [.. followers.Select(id => new LineId(id))] : null,
            await variables.InterestRatesAsync(cancellationToken));
        if (copied.IsFailure)
        {
            return copied.Error;
        }

        BudgetAggregate next = copied.Value;
        if (await context.Budgets.AnyAsync(b => b.Year == next.Year, cancellationToken))
        {
            return new BudgetYearTakenError(next.Year);
        }

        context.Budgets.Add(next);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsTheYearTaken(exception))
        {
            // Someone else made next year's budget between the check and the save
            context.Budgets.Entry(next).State = EntityState.Detached;
            return new BudgetYearTakenError(next.Year);
        }

        return ToDto(next);
    }

    /// <summary>
    /// Reads what a year copy asks about: the triggers, each with its month and whether it has happened, the event lines, the lines planned at R0 all year,
    /// and the lines that can follow inflation.
    /// </summary>
    /// <param name="year">The calendar year to copy.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The checklist, or <see langword="null"/> when the year has no budget.</returns>
    public async Task<CopyChecklistDto?> GetCopyChecklistAsync(int year, CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return null;
        }

        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        decimal? inflation = await InflationAsync(year + 1, cancellationToken);
        return new CopyChecklistDto(
            [
                .. budget.Triggers
                    .OrderBy(t => t.ExpectedMonth)
                    .ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(t => new TriggerDto(t.Id.Value, t.Name, t.ExpectedMonth, t.State))
            ],
            ChecklistLines(budget, budget.EventLinesToChoose(currentMonth)),
            ChecklistLines(budget, budget.LinesPlannedAtZeroAllYear(currentMonth)),
            inflation,
            [
                .. budget.PreviewInflation(inflation)
                    .Select(preview => ToDto(preview, budget, inflation))
                    .OrderBy(l => l.CategoryName, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(l => l.CategoryId)
                    .ThenBy(l => l.Name, StringComparer.OrdinalIgnoreCase)
            ],
            budget.CarriesHomeLoan(currentMonth));
    }

    // The inflation that counts on 1 January of a year, or null when no figure does
    private async Task<decimal?> InflationAsync(int year, CancellationToken cancellationToken) =>
        year <= DateOnly.MaxValue.Year
        && await variables.GetAsync<InflationRate>(new DateOnly(year, 1, 1), cancellationToken) is { } inflation
            ? inflation.Value.Percent
            : null;

    private static CopyInflationLineDto ToDto(InflationPreview preview, BudgetAggregate budget, decimal? inflation) => new(
        preview.Line.Id.Value,
        preview.Line.Name,
        budget.Categories.Single(c => c.Id == preview.Line.CategoryId).Name,
        preview.Line.CategoryId.Value,
        preview.Line.LineType == LineType.Event,
        preview.Line.FollowsInflation,
        preview.Amount.Amount,
        inflation is null ? null : preview.Raised.Amount,
        [
            .. preview.Line.YearlyChanges
                .OrderBy(y => y.FromMonth)
                .Select(y => new CopyYearlyChangeDto(y.FromMonth, y.Percent, y.Amount?.Amount))
        ]);

    private static List<CopyChecklistLineDto> ChecklistLines(BudgetAggregate budget, IEnumerable<Line> lines) =>
    [
        .. lines
            .Select(l => new CopyChecklistLineDto(
                l.Id.Value,
                l.Name,
                budget.Categories.Single(c => c.Id == l.CategoryId).Name))
            .OrderBy(l => l.CategoryName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(l => l.Name, StringComparer.OrdinalIgnoreCase)
    ];

    /// <summary>
    /// Gets the budget for a calendar year.
    /// </summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The year's budget with its category tree, or <see langword="null"/> when the year has none.</returns>
    public async Task<BudgetDto?> GetAsync(int year, CancellationToken cancellationToken)
    {
        // The tree needs only the categories: reuse the budget this request has loaded, else read just them
        if (context.LoadedBudget(year) is { } loaded)
        {
            return ToDto(loaded.Id.Value, loaded.Year, loaded.Categories);
        }

        var found = await context.Budgets
            .AsNoTracking()
            .Where(b => b.Year == year)
            .Select(b => new { b.Id, b.Year, b.Categories })
            .SingleOrDefaultAsync(cancellationToken);

        return found is null ? null : ToDto(found.Id.Value, found.Year, found.Categories);
    }

    /// <summary>
    /// Gets a category of a year's budget, with its subcategories.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="categoryId">The category.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The category, or why it can't be read: the year has no budget or the budget has no such category.</returns>
    public async Task<Result<CategoryDto, BudgetError>> GetCategoryAsync(
        int year,
        Guid categoryId,
        CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.Budgets
            .AsNoTracking()
            .SingleOrDefaultAsync(b => b.Year == year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        CategoryId id = new(categoryId);
        Category? category = budget.Categories.FirstOrDefault(c => c.Id == id);
        if (category is null)
        {
            return new CategoryNotFoundError(id);
        }

        List<CategoryDto> children = CategoryTree.ByName(budget.Categories.Where(c => c.ParentId == id))
            .Select(c => ToDto(c, []))
            .ToList();

        return ToDto(category, children);
    }

    /// <summary>
    /// Lists the years that have a budget, earliest first.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The years with a budget.</returns>
    public async Task<IReadOnlyList<int>> YearsAsync(CancellationToken cancellationToken) =>
        await context.Budgets
            .AsNoTracking()
            .OrderBy(b => b.Year)
            .Select(b => b.Year)
            .ToListAsync(cancellationToken);

    /// <summary>
    /// Adds a category to a year's budget: a top-level one, or a subcategory under a top-level one.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="name">The category's name.</param>
    /// <param name="parentId">The top-level category it sits under, or <see langword="null"/> for a top-level one.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>
    /// and saves the context itself.</param>
    /// <returns>The new category, or why it can't be added: the year has no budget, the name is blank, too long or
    /// taken among its siblings, or the parent isn't in the budget or is itself a subcategory.</returns>
    public async Task<Result<CategoryDto, BudgetError>> AddCategoryAsync(
        int year,
        string? name,
        Guid? parentId,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        Result<Category, BudgetError> added = budget.AddCategory(
            name,
            parentId is { } id ? new CategoryId(id) : null);
        if (added.IsFailure)
        {
            return added.Error;
        }

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return ToDto(added.Value, children: []);
    }

    /// <summary>
    /// Renames a category in a year's budget, moves it, or both. It keeps its ID.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="categoryId">The category to change.</param>
    /// <param name="name">The new name, or <see langword="null"/> to keep it.</param>
    /// <param name="move">Whether to move the category.</param>
    /// <param name="parentId">The top-level category to move it under, or <see langword="null"/> for the top level.
    /// Ignored unless <paramref name="move"/>.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>
    /// and saves the context itself.</param>
    /// <returns>The changed category with its subcategories, or why it can't change: the year has no budget, the
    /// budget has no such category, the name is blank, too long or taken among its new siblings, or the move would
    /// break the two-level rule.</returns>
    public async Task<Result<CategoryDto, BudgetError>> UpdateCategoryAsync(
        int year,
        Guid categoryId,
        string? name,
        bool move,
        Guid? parentId,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        Result<Category, BudgetError> updated = budget.UpdateCategory(
            new CategoryId(categoryId),
            name,
            move,
            parentId is { } id ? new CategoryId(id) : null);
        if (updated.IsFailure)
        {
            return updated.Error;
        }

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        List<CategoryDto> children = CategoryTree.ByName(budget.Categories.Where(c => c.ParentId == updated.Value.Id))
            .Select(c => ToDto(c, []))
            .ToList();
        return ToDto(updated.Value, children);
    }

    /// <summary>
    /// Removes an empty category from a year's budget, for good.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="categoryId">The category to remove.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>
    /// and saves the context itself.</param>
    /// <returns>Nothing on success, or why it can't be removed: the year has no budget, the budget has no such
    /// category, or the category isn't empty.</returns>
    public async Task<UnitResult<BudgetError>> RemoveCategoryAsync(
        int year,
        Guid categoryId,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        CategoryId id = new(categoryId);
        bool hasUnsortedSplits = await context.Payments
            .AnyAsync(
                payment => payment.BudgetId == budget.Id && payment.Splits.Any(split => split.CategoryId == id),
                cancellationToken);
        UnitResult<BudgetError> removed = budget.RemoveCategory(id, hasUnsortedSplits);
        if (removed.IsFailure)
        {
            return removed.Error;
        }

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return removed;
    }

    /// <summary>
    /// Deletes a year's budget as a whole, with everything on it. Beneficiary tags and rental units belong to the
    /// household and stay. A line in next year's budget copied from one of its lines forgets where it came from.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that checks the budget's version first passes
    /// <see langword="false"/> and saves the context itself.</param>
    /// <returns>Nothing on success, or why it can't be deleted: the year has no budget, a line has payments, or the
    /// year has started.</returns>
    public async Task<UnitResult<BudgetError>> DeleteAsync(int year, CancellationToken cancellationToken, bool save = true)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        bool hasPayments = await lineUsage.AnyHasPaymentsAsync([.. budget.Lines.Select(line => line.Id)], cancellationToken);
        UnitResult<BudgetError> deleted = budget.Delete(hasPayments, BudgetCalendar.CurrentMonth(time.GetUtcNow()));
        if (deleted.IsFailure)
        {
            return deleted;
        }

        // The lines go first: they point at categories and payslips, and a category can't go while a line still sits in it
        foreach (Line line in budget.Lines)
        {
            context.Entry(line).State = EntityState.Deleted;
        }

        // What else hangs off the budget goes with it
        context.Budgets.Remove(budget);
        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return deleted;
    }

    /// <summary>
    /// Reads what deleting a year's budget would take with it, and why it can't be deleted if it can't.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>What goes with the budget, or <see langword="null"/> when the year has no budget.</returns>
    public async Task<BudgetDeletionDto?> GetDeletionAsync(int year, CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return null;
        }

        bool hasPayments = await lineUsage.AnyHasPaymentsAsync([.. budget.Lines.Select(line => line.Id)], cancellationToken);
        UnitResult<BudgetError> allowed = budget.CheckDelete(hasPayments, BudgetCalendar.CurrentMonth(time.GetUtcNow()));

        return new BudgetDeletionDto(
            year,
            budget.Categories.Count,
            budget.Lines.Count,
            budget.Payslips.Count,
            budget.Triggers.Count,
            budget.Proposals.Count,
            allowed.IsFailure ? allowed.Error.Message : null);
    }

    private static BudgetDto ToDto(BudgetAggregate budget) => ToDto(budget.Id.Value, budget.Year, budget.Categories);

    private static BudgetDto ToDto(Guid id, int year, IEnumerable<Category> categories)
    {
        ILookup<CategoryId?, Category> byParent = categories.ToLookup(category => category.ParentId);

        return new BudgetDto(
            id,
            year,
            CategoryTree.ByName(byParent[null])
                .Select(category => ToDto(category, CategoryTree.ByName(byParent[category.Id]).Select(child => ToDto(child, [])).ToList()))
                .ToList());
    }

    private static CategoryDto ToDto(Category category, IReadOnlyList<CategoryDto> children) =>
        new(category.Id.Value, category.Name, category.ParentId?.Value, children);

    private static bool IsTheYearTaken(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: BudgetEntityTypeConfiguration.YearIndexName
        };
}
