using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.Enums;
using Menlo.Lib.Purchases.Errors;
using Menlo.Lib.Purchases.ValueObjects;
using Menlo.Lib.Statements.ValueObjects;
using Shouldly;

namespace Menlo.Lib.Tests.Purchases.Entities;

/// <summary>
/// What moves when a product, a group, a text or an item is corrected.
/// </summary>
public sealed class ProductCorrectionTests
{
    private readonly ProductGroup _home = ProductGroup.Create("Home").Value;
    private readonly ProductGroup _paper = ProductGroup.Create("Paper").Value;
    private readonly Product _napkins;
    private readonly Product _serviettes;
    private readonly Spelling _spelling;
    private readonly ItemMatch _following;
    private readonly ItemMatch _movedAway;
    private readonly ItemMatch _movedHere;

    public ProductCorrectionTests()
    {
        _napkins = Product.Create("Paper napkins", _paper.Id).Value;
        _serviettes = Product.Create("Serviettes", _home.Id).Value;
        _spelling = Spelling.Of(SpellingKey.Of(MerchantKey.Of("Spar"), "SRVT 50"), _serviettes.Id, addedProduct: true, addedGroup: true);
        _following = ItemMatch.Of(Item(), _spelling, MatchOrigin.KnownSpelling);
        _movedAway = ItemMatch.Of(Item(), _spelling, MatchOrigin.Answer);
        _movedAway.MoveByHand(_napkins.Id).IsSuccess.ShouldBeTrue();
        _movedHere = ItemMatch.Of(Item(), Spelling.Of(SpellingKey.Of(null, "NAPKIN"), _napkins.Id), MatchOrigin.Answer);
        _movedHere.MoveByHand(_serviettes.Id).IsSuccess.ShouldBeTrue();
    }

    private ItemMatch[] Matches => [_following, _movedAway, _movedHere];

    [Test]
    public void JoiningAProductTakesAllItsItemsAndSpellings()
    {
        _serviettes.JoinInto(_napkins, [_spelling], Matches).IsSuccess.ShouldBeTrue();

        _spelling.ProductId.ShouldBe(_napkins.Id);
        Matches.ShouldAllBe(match => match.ProductId == _napkins.Id);
        _following.Origin.ShouldBe(MatchOrigin.KnownSpelling);
        _movedHere.Origin.ShouldBe(MatchOrigin.ByHand);
        _napkins.Name.ShouldBe("Paper napkins");
        _napkins.GroupId.ShouldBe(_paper.Id);
        (_spelling.AddedProduct || _spelling.AddedGroup).ShouldBeFalse("taking the answer back may not remove the other product");
    }

    [Test]
    public void AProductOrGroupCanNotBeJoinedWithItself()
    {
        _serviettes.JoinInto(_serviettes, [_spelling], Matches).Error.ShouldBeOfType<JoinedWithItselfError>();
        _home.JoinInto(_home, [_serviettes], [_spelling]).Error.ShouldBeOfType<JoinedWithItselfError>();
    }

    [Test]
    public void JoiningAGroupTakesAllItsProducts()
    {
        Product foil = Product.Create("Foil", null).Value;

        _home.JoinInto(_paper, [_serviettes, _napkins, foil], [_spelling]).IsSuccess.ShouldBeTrue();

        _serviettes.GroupId.ShouldBe(_paper.Id);
        foil.GroupId.ShouldBeNull();
        _spelling.AddedProduct.ShouldBeTrue();
        _spelling.AddedGroup.ShouldBeFalse("taking the answer back may not remove the other group");
    }

    [Test]
    public void MovingASpellingTakesItsItemsExceptThoseMovedByHand()
    {
        ProductId tissues = ProductId.NewId();

        _spelling.MoveTo(tissues, Matches).Value.ShouldBe(1);

        _spelling.ProductId.ShouldBe(tissues);
        _following.ProductId.ShouldBe(tissues);
        _movedAway.ProductId.ShouldBe(_napkins.Id);
        _movedHere.ProductId.ShouldBe(_serviettes.Id);
        _spelling.MoveTo(tissues, Matches).Error.ShouldBeOfType<AlreadyThereError>();
    }

    [Test]
    public void MovingAnItemMovesOnlyThatOne()
    {
        _following.MoveByHand(null).IsSuccess.ShouldBeTrue();

        _following.ShouldSatisfyAllConditions(
            match => match.ProductId.ShouldBeNull(),
            match => match.Origin.ShouldBe(MatchOrigin.ByHand),
            match => match.SpellingId.ShouldBeNull());
        _spelling.ProductId.ShouldBe(_serviettes.Id);
        _following.MoveByHand(null).Error.ShouldBeOfType<AlreadyThereError>();
    }

    [Test]
    public void ANameIsTrimmedAndCanNotBeBlankOrTooLong()
    {
        _napkins.Rename(" Napkins ").IsSuccess.ShouldBeTrue();
        _paper.Rename(" Paper things ").IsSuccess.ShouldBeTrue();

        _napkins.Rename(" ").Error.ShouldBeOfType<InvalidProductNameError>();
        _paper.Rename(new string('x', ProductGroup.MaxNameLength + 1)).Error.ShouldBeOfType<InvalidProductGroupNameError>();
        _napkins.Name.ShouldBe("Napkins");
        _paper.Name.ShouldBe("Paper things");
    }

    private static PurchasedItemId Item() => new(PurchaseId.NewId(), 1);
}
