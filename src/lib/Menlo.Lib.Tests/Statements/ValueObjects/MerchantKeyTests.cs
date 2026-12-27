using Menlo.Lib.Statements.ValueObjects;
using Shouldly;

namespace Menlo.Lib.Tests.Statements.ValueObjects;

public sealed class MerchantKeyTests
{
    [Test]
    [Arguments("Corner Shop")]
    [Arguments("CORNER SHOP")]
    [Arguments("Corner Shop 0042")]
    [Arguments("  Corner   Shop ")]
    [Arguments("*Corner\tShop, #7.")]
    [Arguments("12 Corner - Shop")]
    public void DescriptionsThatDifferInCaseDigitsPunctuationAndSpacingAreOneMerchant(string description) =>
        MerchantKey.Of(description).ShouldBe(MerchantKey.Of("corner shop"));

    [Test]
    [Arguments("Corner Shops")]
    [Arguments("Cornershop")]
    public void OtherLettersAreAnotherMerchant(string description) =>
        MerchantKey.Of(description).ShouldNotBe(MerchantKey.Of("Corner Shop"));

    [Test]
    public void ADescriptionWithNoLettersNamesNoMerchant()
    {
        MerchantKey key = MerchantKey.Of("1234 #5");

        key.IsEmpty.ShouldBeTrue();
        key.ToString().ShouldBeEmpty();
    }

    [Test]
    public void AStoredKeyIsTheSameKey() =>
        MerchantKey.FromStored(MerchantKey.Of("Café 9").Value).ShouldBe(MerchantKey.Of("CAFÉ"));
}
