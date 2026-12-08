namespace Menlo.Api.Budget;

/// <summary>
/// Reads a tree of category DTOs in listing order.
/// </summary>
public static class CategoryDtoTree
{
    /// <summary>
    /// Flattens top-level categories into one list: each top-level category, then its subcategories.
    /// </summary>
    /// <param name="categories">The budget's top-level categories, each with its subcategories.</param>
    public static IEnumerable<CategoryDto> Flatten(this IEnumerable<CategoryDto> categories) =>
        categories.SelectMany(top => top.Children.Prepend(top));
}
