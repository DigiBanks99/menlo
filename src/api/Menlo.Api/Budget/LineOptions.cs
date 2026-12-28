using Menlo.AI.Interfaces;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Budget;

/// <summary>
/// The lines and categories of a budget as the model is offered them, each with its category path ("Home / Water").
/// </summary>
public static class LineOptions
{
    private const string PathSeparator = " / ";

    /// <summary>The lines that fit, by path.</summary>
    /// <param name="budget">The budget, with its categories and lines.</param>
    /// <param name="fits">Which lines to offer.</param>
    public static IReadOnlyList<LineOption> LinesOf(BudgetAggregate budget, Func<Line, bool> fits)
    {
        Dictionary<CategoryId, Category> byId = budget.Categories.ToDictionary(category => category.Id);

        return
        [
            .. budget.Lines
                .Where(line => fits(line) && byId.ContainsKey(line.CategoryId))
                .Select(line => new LineOption(line.Id, PathOf(byId[line.CategoryId], byId) + PathSeparator + line.Name))
                .OrderBy(option => option.Path, StringComparer.OrdinalIgnoreCase)
        ];
    }

    /// <summary>The lowest-level categories, by path.</summary>
    /// <param name="budget">The budget, with its categories.</param>
    public static IReadOnlyList<CategoryOption> CategoriesOf(BudgetAggregate budget)
    {
        Dictionary<CategoryId, Category> byId = budget.Categories.ToDictionary(category => category.Id);
        HashSet<CategoryId> parents = [.. budget.Categories.Where(category => category.ParentId is not null).Select(category => category.ParentId!.Value)];

        return
        [
            .. budget.Categories
                .Where(category => !parents.Contains(category.Id))
                .Select(category => new CategoryOption(category.Id, PathOf(category, byId)))
                .OrderBy(option => option.Path, StringComparer.OrdinalIgnoreCase)
        ];
    }

    private static string PathOf(Category category, Dictionary<CategoryId, Category> byId) =>
        category.ParentId is { } parent && byId.TryGetValue(parent, out Category? top)
            ? top.Name + PathSeparator + category.Name
            : category.Name;
}
