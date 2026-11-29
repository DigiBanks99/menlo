using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Ui.Components;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The panel a category row's menu opens: a form that renames or moves the category, and the button that removes it.
/// </summary>
/// <param name="Title">The panel's heading: the category's name.</param>
/// <param name="Subtitle">What the panel is for.</param>
/// <param name="Edit">The form that renames or moves it.</param>
/// <param name="Remove">The form that removes it.</param>
public sealed record BudgetCategoryPanelModel(
    string Title,
    string Subtitle,
    BudgetCategoryEditFormModel Edit,
    BudgetCategoryRemoveFormModel Remove)
{
    /// <summary>The address of the panel for a category.</summary>
    public static string Url(int year, Guid categoryId) => $"{BudgetCategoryEditFormModel.ActionUrl(year, categoryId)}/edit";

    /// <summary>
    /// The panel for one of a budget's categories, or null when the budget has no such category.
    /// </summary>
    /// <param name="year">The budget's year.</param>
    /// <param name="categories">The budget's top-level categories, each with its subcategories.</param>
    /// <param name="categoryId">The category.</param>
    public static BudgetCategoryPanelModel? For(int year, IReadOnlyList<CategoryDto> categories, Guid categoryId)
    {
        CategoryDto? category = categories
            .SelectMany(top => top.Children.Prepend(top))
            .FirstOrDefault(c => c.Id == categoryId);
        if (category is null)
        {
            return null;
        }

        return new BudgetCategoryPanelModel(
            category.Name,
            "Rename it, move it under another category, or remove it.",
            BudgetCategoryEditFormModel.For(year, categories, category.Id)
                .With(category.Name, category.ParentId?.ToString() ?? string.Empty, FormErrors.None),
            BudgetCategoryRemoveFormModel.For(year, category.Id, category.Name));
    }
}

/// <summary>
/// The form that renames a category or moves it, with what was typed and what was wrong with it.
/// </summary>
/// <param name="Action">Where the form sends its changes.</param>
/// <param name="Name">The name typed.</param>
/// <param name="ParentId">The chosen parent as the form sends it, or empty for the top level.</param>
/// <param name="Parents">The choices for the parent: the budget's other top-level categories.</param>
/// <param name="Errors">What is wrong with the form.</param>
public sealed record BudgetCategoryEditFormModel(
    string Action,
    string Name,
    string ParentId,
    IReadOnlyList<MnlOption> Parents,
    FormErrors Errors)
{
    /// <summary>The address of a category of a year's budget, which the form changes and the remove button removes.</summary>
    public static string ActionUrl(int year, Guid categoryId) => $"{BudgetCategoryFormModel.ActionUrl(year)}/{categoryId}";

    /// <summary>An empty form for a category: it can go under any top-level category but itself.</summary>
    public static BudgetCategoryEditFormModel For(int year, IReadOnlyList<CategoryDto> categories, Guid categoryId) =>
        new(
            ActionUrl(year, categoryId),
            string.Empty,
            string.Empty,
            [.. categories.Where(c => c.Id != categoryId).Select(c => new MnlOption(c.Id.ToString(), c.Name))],
            FormErrors.None);

    /// <summary>The same form with what was typed and what was wrong with it.</summary>
    public BudgetCategoryEditFormModel With(string name, string parentId, FormErrors errors) =>
        this with { Name = name, ParentId = parentId, Errors = errors };
}

/// <summary>
/// The form that removes a category, and why it couldn't when it was refused.
/// </summary>
/// <param name="Action">Where the form sends the removal.</param>
/// <param name="Message">What removing it means.</param>
/// <param name="Label">The button's text.</param>
/// <param name="Error">Why it couldn't be removed, or null.</param>
public sealed record BudgetCategoryRemoveFormModel(string Action, string Message, string Label, string? Error = null)
{
    /// <summary>The form for a category.</summary>
    public static BudgetCategoryRemoveFormModel For(int year, Guid categoryId, string name) =>
        new(
            BudgetCategoryEditFormModel.ActionUrl(year, categoryId),
            $"Removing {name} can't be undone. Only an empty category can be removed.",
            $"Remove {name}");
}
