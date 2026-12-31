using Menlo.Lib.Purchases.ValueObjects;
using Shouldly;

namespace Menlo.Lib.Tests.Purchases.ValueObjects;

public sealed class ComparedTextTests
{
    [Test]
    [Arguments("PNP TOM PRSV 450G", "TOM PRSV")]
    [Arguments("Chkrs Tomato Presrv 1kg", "TOMATO PRESRV")]
    [Arguments("PNP SPAR ROLLS", "SPAR ROLLS")]
    public void TheSizeAndThePrefixOfTheShopAreLeftOut(string text, string compared) => Of(text).ShouldBe(compared);

    [Test]
    [Arguments("PNP", "PNP")]
    [Arguments("PNP 450G", "PNP")]
    [Arguments("PNP -", "PNP -")]
    public void APrefixStaysWhenNothingElseWouldBeLeft(string text, string compared) => Of(text).ShouldBe(compared);

    [Test]
    [Arguments("TOM PNP PRSV", "TOM PNP PRSV")]
    [Arguments("PEPPER BLK", "PEPPER BLK")]
    public void APrefixCountsOnlyAsTheFirstWord(string text, string compared) => Of(text).ShouldBe(compared);

    private static string Of(string text) => ComparedText.Of(SpellingText.Of(text));
}
