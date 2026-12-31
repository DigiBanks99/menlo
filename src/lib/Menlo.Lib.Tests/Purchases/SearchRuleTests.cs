using Menlo.Lib.Purchases;
using Menlo.Lib.Purchases.ValueObjects;
using Shouldly;

namespace Menlo.Lib.Tests.Purchases;

public sealed class SearchRuleTests
{
    private static readonly ProductId Onions = ProductId.NewId();
    private static readonly ProductId Bread = ProductId.NewId();
    private static readonly ProductId Milk = ProductId.NewId();

    [Test]
    [Arguments(0.50, true)]
    [Arguments(0.49, false)]
    public void TheProductThatBothPutFirstCountsWhenTheSpellingIsClose(double spelling, bool matches) =>
        SearchRule.Match([new(Bread, 0.2), new(Onions, spelling)], [new(Onions, 0.6), new(Bread, 0.5)], 0.5).ShouldBe(matches ? Onions : null);

    [Test]
    public void AMemberDecidesWhenTheSearchesDontAgree()
    {
        SearchRule.Match([new(Onions, 0.9)], [new(Bread, 0.9), new(Onions, 0.8)], 0.5).ShouldBeNull();
        SearchRule.Match([new(Onions, 0.9)], [], 0.5).ShouldBeNull();
        SearchRule.Match([], [new(Onions, 0.9)], 0.5).ShouldBeNull();
        SearchRule.Match([], [], 0).ShouldBeNull();
        SearchRule.Match([new(Bread, 1), new(Onions, 1)], [new(Bread, 0.9)], 0.5).ShouldBeNull("two are first");
    }

    [Test]
    public void TheMeaningCountsMostInTheOrder()
    {
        IReadOnlyList<ScoredProduct> ranked = SearchRule.Rank([new(Bread, 0.9), new(Onions, 0.4)], [new(Onions, 0.8), new(Milk, 0.7), new(Bread, 0.4)]);

        ranked.Select(product => product.Id).ShouldBe([Onions, Bread, Milk]);
        ranked[0].Score.ShouldBe(0.68, 1e-9);
        ranked[1].Score.ShouldBe(0.55, 1e-9);
        ranked[2].Score.ShouldBe(0.49, 1e-9);
    }

    [Test]
    public void TheSpellingCountsAloneWhereTheMeaningIsNotKnown()
    {
        SearchRule.Rank([new(Bread, 0.9), new(Onions, 0.4)], []).ShouldBe([new(Bread, 0.9), new(Onions, 0.4)]);
        SearchRule.Rank([new(Bread, 0.9)], [new(Onions, 0.8)])[0].ShouldBe(new(Bread, 0.9));
    }
}
