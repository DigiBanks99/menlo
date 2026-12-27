using Menlo.Api.Receipts;
using Menlo.Api.Ui.Receipts;
using Menlo.Ui.Components;

namespace Menlo.Api.Tests.Ui.Receipts;

public sealed class ReceiptsPresentationTests
{
    [Test]
    [Arguments("Waiting", "waiting", "Waiting", MnlTone.Neutral)]
    [Arguments("Reading", "reading", "Reading", MnlTone.Info)]
    [Arguments("ReadyToCheck", "ready", "Ready to check", MnlTone.Success)]
    [Arguments("CouldntRead", "unreadable", "Couldn't read", MnlTone.Warning)]
    public void AReceiptsStatusReadsInWords(string status, string key, string label, MnlTone tone)
    {
        ReceiptsPresentation.StatusKey(status).ShouldBe(key);
        ReceiptsPresentation.StatusLabel(status).ShouldBe(label);
        ReceiptsPresentation.StatusTone(status).ShouldBe(tone);
    }

    [Test]
    public void WhenAReceiptWasTakenIsInSouthAfricanTime()
    {
        // 12:05 UTC is 14:05 in South Africa, all year
        ReceiptsPresentation.Taken(new DateTimeOffset(2026, 11, 27, 12, 5, 0, TimeSpan.Zero)).ShouldBe("27 Nov, 14:05");
    }

    [Test]
    [Arguments(1, "1 photo")]
    [Arguments(2, "2 photos")]
    [Arguments(3, "3 photos")]
    public void HowManyPhotosAReceiptHolds(int count, string expected) => ReceiptsPresentation.Photos(count).ShouldBe(expected);

    [Test]
    [Arguments(0, 0, "", "receipts waiting to be checked")]
    [Arguments(1, 0, "1", "receipt waiting to be checked")]
    [Arguments(12, 0, "12", "receipts waiting to be checked")]
    [Arguments(0, 1, "1", "statement waiting to be checked")]
    [Arguments(0, 2, "2", "statements waiting to be checked")]
    [Arguments(1, 2, "3", "receipts and statements waiting to be checked")]
    public void TheCountHidesWhenThereAreNone(int receipts, int statements, string text, string label)
    {
        ReceiptCountModel model = new(receipts, statements);

        model.Text.ShouldBe(text);
        model.Label.ShouldBe(label);
    }

    [Test]
    public void ARowOffersToDiscardItsReceipt()
    {
        Guid id = Guid.NewGuid();
        ReceiptSummaryDto receipt = new(id, 2026, "ReadyToCheck", Guid.NewGuid(), new DateTimeOffset(2026, 11, 27, 12, 5, 0, TimeSpan.Zero), 2, null);

        ReceiptRowModel row = ReceiptRowModel.From(receipt);

        row.ShouldSatisfyAllConditions(
            r => r.Status.ShouldBe("ready"),
            r => r.StatusLabel.ShouldBe("Ready to check"),
            r => r.Photos.ShouldBe("2 photos"),
            r => r.DiscardUrl.ShouldBe($"/receipts/2026/{id}"),
            r => r.DiscardConfirm.ShouldContain("Discard this receipt?"));
    }

    [Test]
    public void TheUploadFormSaysTheSlipIsBeingReadAfterSending()
    {
        ReceiptUploadFormModel form = ReceiptUploadFormModel.Blank(2026, "/budgets?year=2026").AfterSending();

        form.ShouldSatisfyAllConditions(
            f => f.Action.ShouldBe("/receipts/2026"),
            f => f.Sent.ShouldBe("Reading the slip… You can close this."),
            f => f.Errors.IsValid.ShouldBeTrue());
    }
}
