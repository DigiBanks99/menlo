using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Receipts.Entities;
using Menlo.Lib.Receipts.ValueObjects;
using Shouldly;

namespace Menlo.Lib.Tests.Receipts.ValueObjects;

public sealed class ReceiptCheckTests
{
    private static readonly UserId Member = UserId.NewId();
    private static readonly LineId Groceries = LineId.NewId();
    private static readonly CategoryId Home = CategoryId.NewId();

    // 28 November 2026 at 09:30 in Johannesburg
    private static readonly DateTimeOffset TakenAt = new(2026, 11, 28, 9, 30, 0, TimeSpan.FromHours(2));

    private static Money Zar(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static ReceiptLine Item(string description, decimal amount) => new(description, Zar(amount));

    private static ProposedSplit OnGroceries(decimal amount) => new(Groceries, null, Zar(amount), [Item("Food", amount)]);

    private static ProposedSplit Unsorted(decimal amount) => new(null, Home, Zar(amount), [Item("Mystery", amount)]);

    private static ReceiptReading Reading(decimal? total, params ProposedSplit[] splits) =>
        new(
            total is { } value ? Zar(value) : null,
            new DateOnly(2026, 11, 27),
            "Pick n Pay",
            false,
            [.. splits.SelectMany(split => split.Items)],
            null,
            false)
        {
            Splits = splits
        };

    private static Receipt ReceiptWith(ReceiptReading reading, DateTimeOffset? takenAt = null)
    {
        Receipt receipt = Receipt.Send(2026, Member, takenAt ?? TakenAt, [[1]], null).Value;
        receipt.StartReading();
        receipt.Read(reading);
        return receipt;
    }

    [Test]
    public void ASlipThatAddsUpIsFilledInWithNothingFlagged()
    {
        ReceiptCheck check = ReceiptCheck.Of(ReceiptWith(Reading(80m, OnGroceries(50m), OnGroceries(30m)) with { IsRefund = false }));

        ItShouldFillInThePayment();
        ItShouldMarkNothingAsCouldntRead();
        ItShouldFlagNothing();

        void ItShouldFillInThePayment() => check.Payment.ShouldSatisfyAllConditions(
            p => p.Kind.ShouldBe(PaymentKind.ExpensePayment),
            p => p.Date.ShouldBe(new DateOnly(2026, 11, 27)),
            p => p.Amount.ShouldBe(Zar(80m)),
            p => p.Member.ShouldBe(Member),
            p => p.Note.ShouldBe("Pick n Pay"),
            p => p.Splits.Select(s => s.Amount).ShouldBe([Zar(50m), Zar(30m)]));

        void ItShouldMarkNothingAsCouldntRead() => check.CouldntRead.ShouldBeEmpty();

        void ItShouldFlagNothing() => check.Messages.ShouldBeEmpty();
    }

    [Test]
    public void ARefundSetsTheKind()
    {
        ReceiptCheck check = ReceiptCheck.Of(ReceiptWith(Reading(50m, OnGroceries(50m)) with { IsRefund = true }));

        check.Payment.Kind.ShouldBe(PaymentKind.Refund);
    }

    [Test]
    public void ItemsThatFallShortOfTheTotalAreFlaggedAndTheDifferenceIsUnsorted()
    {
        ReceiptCheck check = ReceiptCheck.Of(ReceiptWith(Reading(420m, OnGroceries(395m))));

        ItShouldSayHowFarTheyFall();
        ItShouldPutTheDifferenceOnAnUnsortedSplit();
        ItShouldAddUpToTheTotal();

        void ItShouldSayHowFarTheyFall() => check.Messages.ShouldContain("The items add up to R395, the slip says R420");

        void ItShouldPutTheDifferenceOnAnUnsortedSplit() => check.Payment.Splits.Last().ShouldSatisfyAllConditions(
            s => s.IsUnsorted.ShouldBeTrue(),
            s => s.CategoryId.ShouldBeNull(),
            s => s.Amount.ShouldBe(Zar(25m)),
            s => s.Items.ShouldBeEmpty());

        void ItShouldAddUpToTheTotal() => check.Payment.Splits.Sum(s => s.Amount.Amount).ShouldBe(420m);
    }

    [Test]
    public void ItemsThatExceedTheTotalAreFlaggedWithCents()
    {
        ReceiptCheck check = ReceiptCheck.Of(ReceiptWith(Reading(100m, OnGroceries(1234.50m))));

        check.Messages.ShouldContain("The items add up to R1 234.50, the slip says R100");
        check.Payment.Splits.Count.ShouldBe(1);
    }

    [Test]
    public void ASlipWithNoItemsPutsItsWholeTotalOnAnUnsortedSplit()
    {
        ReceiptCheck check = ReceiptCheck.Of(ReceiptWith(Reading(60m)));

        check.Payment.Splits.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            s => s.IsUnsorted.ShouldBeTrue(),
            s => s.Amount.ShouldBe(Zar(60m)));
        check.Messages.ShouldBe(["R60 not sorted"]);
    }

    [Test]
    public void ItemsNotSortedAreAddedUp()
    {
        ReceiptCheck check = ReceiptCheck.Of(ReceiptWith(Reading(80m, OnGroceries(50m), Unsorted(25m), new ProposedSplit(null, null, Zar(5m), [Item("Odd", 5m)]))));

        check.Messages.ShouldBe(["R30 not sorted"]);
    }

    [Test]
    public void TheDifferenceCountsAsNotSorted()
    {
        ReceiptCheck check = ReceiptCheck.Of(ReceiptWith(Reading(420m, OnGroceries(370m), Unsorted(25m))));

        check.Messages.ShouldBe(
        [
            "The items add up to R395, the slip says R420",
            "R50 not sorted"
        ]);
    }

    [Test]
    public void MoreThanOneTotalIsFlagged()
    {
        ReceiptCheck check = ReceiptCheck.Of(ReceiptWith(Reading(50m, OnGroceries(50m)) with { SawMoreThanOneTotal = true }));

        check.Messages.ShouldBe(["This photo may hold more than one slip"]);
    }

    [Test]
    [Arguments("2026-10-28", false)]
    [Arguments("2026-10-27", true)]
    [Arguments("2026-12-28", false)]
    [Arguments("2026-12-29", true)]
    [Arguments("2025-11-27", true)]
    public void ADateMoreThanAMonthFromTheDayThePhotoWasTakenIsFlagged(string date, bool flagged)
    {
        ReceiptCheck check = ReceiptCheck.Of(ReceiptWith(Reading(50m, OnGroceries(50m)) with { Date = DateOnly.Parse(date) }));

        check.Messages.Any(m => m.Contains("more than a month from the day the photo was taken", StringComparison.Ordinal)).ShouldBe(flagged);
        if (flagged)
        {
            check.Messages.ShouldHaveSingleItem().ShouldStartWith("The date, ");
        }
    }

    [Test]
    public void TheDayThePhotoWasTakenIsByJohannesburgTime()
    {
        // 22:30 UTC on 30 November is 00:30 on 1 December in Johannesburg, so 1 November is a month before
        DateTimeOffset takenAt = new(2026, 11, 30, 22, 30, 0, TimeSpan.Zero);

        ReceiptCheck onTheEdge = ReceiptCheck.Of(ReceiptWith(Reading(50m, OnGroceries(50m)) with { Date = new DateOnly(2026, 11, 1) }, takenAt));
        ReceiptCheck pastIt = ReceiptCheck.Of(ReceiptWith(Reading(50m, OnGroceries(50m)) with { Date = new DateOnly(2026, 10, 31) }, takenAt));

        onTheEdge.Messages.ShouldBeEmpty();
        pastIt.Messages.ShouldHaveSingleItem().ShouldContain("31 October 2026");
    }

    [Test]
    public void AReadingWithGapsMarksEachOne()
    {
        ReceiptReading reading = ReceiptReading.Empty with { Lines = [Item("Bread", 20m)] };

        ReceiptCheck check = ReceiptCheck.Of(ReceiptWith(reading));

        ItShouldMarkWhatWasntRead();
        ItShouldLeaveThoseFieldsEmpty();
        ItShouldStillDefaultTheMember();

        void ItShouldMarkWhatWasntRead() =>
            check.CouldntRead.ShouldBe([ReceiptFormField.Amount, ReceiptFormField.Date, ReceiptFormField.Note]);

        void ItShouldLeaveThoseFieldsEmpty() => check.Payment.ShouldSatisfyAllConditions(
            p => p.Amount.ShouldBeNull(),
            p => p.Date.ShouldBeNull(),
            p => p.Note.ShouldBeNull());

        void ItShouldStillDefaultTheMember() => check.Payment.Member.ShouldBe(Member);
    }

    [Test]
    public void AReceiptThatCouldntBeReadGivesAnEmptyFormWithEverythingMarked()
    {
        Receipt receipt = Receipt.Send(2026, Member, TakenAt, [[1]], null).Value;
        receipt.StartReading();
        receipt.Read(ReceiptReading.Empty);

        ReceiptCheck check = ReceiptCheck.Of(receipt);

        check.CouldntRead.ShouldBe([ReceiptFormField.Amount, ReceiptFormField.Date, ReceiptFormField.Note]);
        check.Payment.Splits.ShouldBeEmpty();
        check.Messages.ShouldBeEmpty();
        check.Payment.Member.ShouldBe(Member);
    }

    [Test]
    public void ADiscountOnTheWholeReceiptIsTakenOffTheSplits()
    {
        ReceiptReading reading = Reading(247.95m, OnGroceries(200m), Unsorted(62.95m)) with { Discounts = [new("Loyalty", Zar(10m)), new(null, Zar(5m))] };

        ReceiptCheck check = ReceiptCheck.Of(ReceiptWith(reading));

        check.Payment.Splits.Select(split => split.Amount).ShouldBe([Zar(188.59m), Zar(59.36m)]);
        check.SharedDiscount.ShouldBe(Zar(15m));
        check.Messages.ShouldBe(["R59.36 not sorted"]);
    }

    [Test]
    public void WhatIsLeftAfterSharingFollowsTheRulesForItemsThatDontAddUp()
    {
        ReceiptCheck under = ReceiptCheck.Of(ReceiptWith(Reading(90m, OnGroceries(100m)) with { Discounts = [new(null, Zar(15m))] }));
        ReceiptCheck over = ReceiptCheck.Of(ReceiptWith(Reading(80m, OnGroceries(100m)) with { Discounts = [new(null, Zar(15m))] }));

        under.Payment.Splits.Select(split => split.Amount).ShouldBe([Zar(85m), Zar(5m)]);
        under.Messages.ShouldBe(["The items add up to R85, the slip says R90", "R5 not sorted"]);
        over.Payment.Splits.Select(split => split.Amount).ShouldBe([Zar(85m)]);
        over.Messages.ShouldBe(["The items add up to R85, the slip says R80"]);
    }

    [Test]
    public void ADiscountLargerThanTheSplitsIsNotShared()
    {
        ReceiptCheck check = ReceiptCheck.Of(ReceiptWith(Reading(40m, OnGroceries(50m)) with { Discounts = [new(null, Zar(60m))] }));

        check.Payment.Splits.Select(split => split.Amount).ShouldBe([Zar(50m)]);
        check.SharedDiscount.ShouldBeNull();
        check.Messages.ShouldBe(["The items add up to R50, the slip says R40"]);
    }

    [Test]
    public void ASplitThatWasDiscountedAwayIsLeftOut()
    {
        ReceiptCheck check = ReceiptCheck.Of(ReceiptWith(Reading(50m, OnGroceries(50m), Unsorted(0m))));

        check.Payment.Splits.ShouldHaveSingleItem().LineId.ShouldBe(Groceries);
        check.Messages.ShouldBeEmpty();
    }

    [Test]
    public void ACorrectedPriceChangesItsSplitAndTheMessages()
    {
        ReceiptReading reading = Reading(100m, OnGroceries(34.99m), Unsorted(45.01m));
        CheckedItems corrected = CheckedItems.Of(reading, [new(Item("Food", 54.99m), 1), new(Item("Mystery", 45.01m), 2)], []).Value;

        ReceiptCheck before = ReceiptCheck.Of(ReceiptWith(reading));
        ReceiptCheck after = ReceiptCheck.Of(ReceiptWith(reading), corrected, Zar(100m));

        before.Payment.Splits.Select(split => split.Amount).ShouldBe([Zar(34.99m), Zar(45.01m), Zar(20m)]);
        after.Payment.Splits.Select(split => split.Amount).ShouldBe([Zar(54.99m), Zar(45.01m)]);
        after.Messages.ShouldBe(["R45.01 not sorted"]);
    }

    [Test]
    public void ACorrectedTotalMovesTheDifferenceAndTheFieldStaysMarkedAsNotRead()
    {
        ReceiptReading reading = Reading(null, OnGroceries(50m));

        ReceiptCheck check = ReceiptCheck.Of(ReceiptWith(reading), CheckedItems.Of(reading), Zar(60m));

        check.Payment.Amount.ShouldBe(Zar(60m));
        check.Payment.Splits.Select(split => split.Amount).ShouldBe([Zar(50m), Zar(10m)]);
        check.CouldntRead.ShouldBe([ReceiptFormField.Amount]);
    }

    [Test]
    public void NothingIsSaidOfTheProposedSplitsOnceTheMemberChangedOne()
    {
        ReceiptReading reading = Reading(80m, OnGroceries(50m), Unsorted(35m)) with { Discounts = [new(null, Zar(10m))] };

        ReceiptCheck check = ReceiptCheck.Of(ReceiptWith(reading), CheckedItems.Of(reading), Zar(80m), ownSplits: true);

        check.Messages.ShouldBe(["The items add up to R75, the slip says R80"]);
        check.SharedDiscount.ShouldBeNull();
    }
}
