using Menlo.Lib.Purchases.ValueObjects;
using Shouldly;

namespace Menlo.Lib.Tests.Purchases.ValueObjects;

public sealed class EmbeddedTextTests
{
    [Test]
    public void AnItemIsAskedForWithoutItsSizeAndShop() =>
        EmbeddedText.OfItem("PNP Tom  PRSV 450G").ShouldBe("task: search result | query: tom prsv");

    [Test]
    public void AProductIsATextWithoutATitle() => EmbeddedText.OfProduct("Tomato jam").ShouldBe("title: none | text: tomato jam");
}
