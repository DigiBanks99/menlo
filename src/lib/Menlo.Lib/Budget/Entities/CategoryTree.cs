namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// The order a budget's categories are listed in: each top-level category by name, followed by its subcategories by
/// name, ignoring case.
/// </summary>
public static class CategoryTree
{
    /// <summary>
    /// Puts categories in name order, ignoring case.
    /// </summary>
    /// <param name="categories">The categories to order.</param>
    public static IEnumerable<Category> ByName(IEnumerable<Category> categories) =>
        categories.OrderBy(category => category.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Puts a budget's categories in tree order: a top-level category, then its subcategories, for each top-level
    /// category in turn.
    /// </summary>
    /// <param name="categories">The budget's categories.</param>
    public static IEnumerable<Category> InTreeOrder(IEnumerable<Category> categories)
    {
        List<Category> all = [.. categories];
        foreach (Category top in ByName(all.Where(category => category.IsTopLevel)))
        {
            yield return top;
            foreach (Category child in ByName(all.Where(category => category.ParentId == top.Id)))
            {
                yield return child;
            }
        }
    }
}
