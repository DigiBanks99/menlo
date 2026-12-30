using Menlo.Lib.Purchases.ValueObjects;
using Shouldly;

namespace Menlo.Lib.Tests.Purchases.ValueObjects;

public sealed class ItemSizeTests
{
    [Test]
    [Arguments("PNP TOM PRSV 450G", "450G")]
    [Arguments("COKE 1.5 L", "1.5 L")]
    [Arguments("SASKO BRN 700G", "700G")]
    [Arguments("ROLLS X6", "X6")]
    [Arguments("Eggs x 18", "x 18")]
    [Arguments("CASTLE 6PK", "6PK")]
    [Arguments("Milk 2l", "2l")]
    [Arguments("JUICE 1,5L", "1,5L")]
    [Arguments("ROOIBOS 80'S", "80'S")]
    [Arguments("NAPPIES 60S", "60S")]
    public void ASizeIsFoundAsItWasPrinted(string text, string size) => ItemSize.In(text).ShouldBe(size);

    [Test]
    [Arguments("COKE 330ML X6", "X6")]
    [Arguments("6PK COKE 330ML", "330ML")]
    [Arguments("COKE 6X330ML", "330ML")]
    [Arguments("COKE 6 X 330ML", "330ML")]
    public void TheLastOfSeveralSizesCounts(string text, string size) => ItemSize.In(text).ShouldBe(size);

    [Test]
    [Arguments("V BELT")]
    [Arguments("7UP")]
    [Arguments("BREAD 2 X 19.90")]
    [Arguments("ART 450GX")]
    [Arguments("BOX6")]
    [Arguments("KG")]
    [Arguments("")]
    [Arguments(null)]
    public void ATextWithoutASizeHasNone(string? text) => ItemSize.In(text).ShouldBeNull();
}
