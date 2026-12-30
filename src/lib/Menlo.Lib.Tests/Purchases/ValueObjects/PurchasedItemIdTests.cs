using Menlo.Lib.Purchases.ValueObjects;
using Shouldly;

namespace Menlo.Lib.Tests.Purchases.ValueObjects;

public sealed class PurchasedItemIdTests
{
    [Test]
    public void AnAddressGivesTheItemBack()
    {
        PurchasedItemId id = new(PurchaseId.NewId(), 12);

        PurchasedItemId.Parse(id.ToString(), null).ShouldBe(id);
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("-1")]
    [Arguments("5")]
    [Arguments("d2719b1e-8a5c-4f0e-9f57-2f1f3f0c8a11")]
    [Arguments("d2719b1e-8a5c-4f0e-9f57-2f1f3f0c8a11-")]
    [Arguments("d2719b1e-8a5c-4f0e-9f57-2f1f3f0c8a11-x")]
    public void AnythingElseIsNoItem(string? text) => PurchasedItemId.TryParse(text, null, out _).ShouldBeFalse();
}
