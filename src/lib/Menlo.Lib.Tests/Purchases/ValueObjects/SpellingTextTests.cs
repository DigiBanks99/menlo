using Menlo.Lib.Purchases.ValueObjects;
using Menlo.Lib.Statements.ValueObjects;
using Shouldly;

namespace Menlo.Lib.Tests.Purchases.ValueObjects;

public sealed class SpellingTextTests
{
    [Test]
    [Arguments("PNP TOM PRSV 450G", "PNP TOM PRSV")]
    [Arguments("Pnp Tom Prsv 1kg", "PNP TOM PRSV")]
    [Arguments("  pnp   tom\u00a0prsv ", "PNP TOM PRSV")]
    [Arguments("6PK COKE 330ML", "COKE")]
    [Arguments("COKE 1.5 L ZERO", "COKE ZERO")]
    [Arguments("7UP", "7UP")]
    [Arguments("BREAD 2 X 19.90", "BREAD 2 X 19.90")]
    public void TheSizeCapitalsAndSpacesDoNotCount(string text, string spelling) => SpellingText.Of(text).Value.ShouldBe(spelling);

    [Test]
    [Arguments("450G", "450G")]
    [Arguments("- 1.5 l", "- 1.5 L")]
    [Arguments("X6", "X6")]
    public void TheWholeTextCountsWhenItIsOnlyASize(string text, string spelling) => SpellingText.Of(text).Value.ShouldBe(spelling);

    [Test]
    public void TheSameTextWithAnotherSizeIsTheSameSpelling() => SpellingText.Of("PNP TOM PRSV 450G").ShouldBe(SpellingText.Of("Pnp Tom Prsv 1kg"));

    [Test]
    public void ReceiptsWithoutAShopCountAsOneShop()
    {
        SpellingKey.Of(null, "Milk 2L").ShouldBe(SpellingKey.Of(null, "MILK 1L"));
        SpellingKey.Of(null, "Milk 2L").ShouldNotBe(SpellingKey.Of(MerchantKey.Of("Spar"), "Milk 2L"));
    }
}
