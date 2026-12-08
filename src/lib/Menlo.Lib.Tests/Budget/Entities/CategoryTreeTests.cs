using Menlo.Lib.Budget.Entities;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget.Entities;

public sealed class CategoryTreeTests
{
    [Test]
    public void CategoriesAreListedByTopLevelNameThenTheirChildrenByName()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category transport = budget.AddCategory("transport", parentId: null).Value;
        Category home = budget.AddCategory("Home", parentId: null).Value;
        Category rent = budget.AddCategory("rent", home.Id).Value;
        Category bonds = budget.AddCategory("Bonds", home.Id).Value;
        Category fuel = budget.AddCategory("Fuel", transport.Id).Value;

        IEnumerable<Category> ordered = CategoryTree.InTreeOrder(budget.Categories);

        ordered.ShouldBe([home, bonds, rent, transport, fuel]);
    }
}
