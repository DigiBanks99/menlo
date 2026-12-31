using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Receipts;
using Menlo.Api.Ui.Budgets;
using Menlo.Api.Ui.Purchases;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Purchases;
using Menlo.Lib.Receipts.Errors;
using Menlo.Ui.Components;
using System.Globalization;

namespace Menlo.Api.Ui.Receipts;

/// <summary>
/// Reads what the check page shows and what its form offers, from the same handlers as the JSON endpoints.
/// </summary>
public sealed class ReceiptCheckLoader(
    ReceiptHandlers receipts,
    BudgetPlanHandlers plans,
    MemberHandlers members,
    IPurchases purchases,
    ProductCatalogue catalogue)
{
    /// <summary>
    /// The check page for a receipt, or why it can't be checked: it isn't in the year, or it hasn't been read. Only a member who
    /// can edit the budget can say what an item is.
    /// </summary>
    public async Task<Result<ReceiptCheckPageModel, ReceiptError>> LoadAsync(int year, Guid id, bool canEdit, CancellationToken cancellationToken)
    {
        if (await receipts.GetAsync(year, id, cancellationToken) is not { } receipt)
        {
            return new ReceiptNotFoundError(year, id);
        }

        Result<ReceiptCheckDto, ReceiptError> check = await receipts.CheckAsync(year, id, cancellationToken);
        if (check.IsFailure)
        {
            return check.Error;
        }

        Checked found = new(receipt, check.Value);
        BudgetPaymentFormModel form = await FilledInAsync(year, id, found, cancellationToken);

        ReceiptItemsInput items = ReceiptItemsInput.Of(receipt.Reading);

        return PageOf(year, id, found, form, items, string.Empty, canEdit ? await ProductsAsync(items, receipt, form.Note, cancellationToken) : null);
    }

    /// <summary>
    /// The page again around a form as the member left it, for the form's refreshes and refusals. The change that is named in the
    /// form is applied to the items. The splits are proposed again from the items and the amount, until the member changed one.
    /// </summary>
    public async Task<Result<ReceiptCheckPageModel, ReceiptError>> ReloadAsync(
        int year,
        Guid id,
        IFormCollection submitted,
        bool canEdit,
        CancellationToken cancellationToken)
    {
        if (await receipts.GetAsync(year, id, cancellationToken) is not { } receipt)
        {
            return new ReceiptNotFoundError(year, id);
        }

        string changed = submitted[BudgetPaymentFormModel.Changed].ToString();
        ReceiptItemsInput items = ReceiptItemsInput.From(submitted, receipt.Reading).Apply(changed);
        if (!canEdit)
        {
            items = items.WithoutAnswers();
        }
        else if (changed.Length == 0)
        {
            items = items.WithTypedProduct();
        }

        List<BudgetPaymentSplitInput> splits = SplitsIn(submitted);
        bool ownSplits = changed is "split" or "add-split"
            || changed.StartsWith("remove-split-", StringComparison.Ordinal)
            || submitted[BudgetPaymentReceipt.ProposedSplits] != BudgetPaymentFormModel.TextOf(splits);
        decimal? total = BudgetPaymentFormModel.TryAmount(submitted["amount"].ToString(), out decimal amount) && Money.IsStorable(amount) ? amount : null;

        Result<ReceiptCheckDto, ReceiptError> check = await receipts.CheckAsync(year, id, items.Request, total, ownSplits, cancellationToken);
        if (check.IsFailure)
        {
            return check.Error;
        }

        Checked found = new(receipt, check.Value, ownSplits);
        BudgetPaymentFormModel form = await FormAsync(
            year,
            id,
            found,
            submitted["kind"].ToString(),
            submitted["date"].ToString(),
            submitted["amount"].ToString(),
            submitted["member"].ToString(),
            submitted["note"].ToString(),
            ownSplits ? splits : ProposedSplits(check.Value),
            cancellationToken);

        return PageOf(year, id, found, form, items, changed, canEdit ? await ProductsAsync(items, receipt, form.Note, cancellationToken) : null);
    }

    /// <summary>The products that can be chosen for the open item: the ones that are new on the receipt, and the ones Menlo has.</summary>
    public async Task<ProductResultsModel> SearchAsync(string text, IFormCollection submitted, CancellationToken cancellationToken) =>
        ReceiptItemProducts.Found(
            text,
            ReceiptItemsInput.From(submitted, reading: null),
            text.Length == 0 ? null : await catalogue.SearchAsync(text, cancellationToken));

    /// <summary>Where Close and Cancel go back to: the budget view the receipt came from, or else the year's budget.</summary>
    public static string CloseUrl(int year, string? budgetView) => budgetView ?? new BudgetQuery(year).Url();

    /// <summary>
    /// Where a saved or discarded receipt leaves the member: the receipts list while other receipts wait, otherwise the budget.
    /// </summary>
    public async Task<string> AfterUrlAsync(int year, string? budgetView, CancellationToken cancellationToken) =>
        (await receipts.ListAllAsync(cancellationToken)).Count > 0
            ? ReceiptsQuery.Url(budgetView)
            : CloseUrl(year, budgetView);

    /// <summary>The receipt's budget view, or null when it has none or the receipt has gone.</summary>
    public async Task<string?> BudgetViewAsync(int year, Guid id, CancellationToken cancellationToken) =>
        (await receipts.GetAsync(year, id, cancellationToken))?.BudgetView;

    private sealed record Checked(ReceiptDto Receipt, ReceiptCheckDto Check, bool OwnSplits = false);

    private static ReceiptCheckPageModel PageOf(int year, Guid id, Checked found, BudgetPaymentFormModel form, ReceiptItemsInput items, string changed, ReceiptItemProducts? products) => new(
        form,
        ReceiptItemsModel.Of(items, found.Check.Difference, form.KindValue, form.RefreshUrl, changed, products),
        ReceiptCheckPageModel.PhotosOf(year, id, found.Receipt.Photos),
        found.Receipt.Status == "CouldntRead",
        ReceiptsPresentation.Taken(found.Receipt.TakenAt),
        found.Receipt.BudgetView,
        CloseUrl(year, found.Receipt.BudgetView),
        ReceiptCheckPageModel.DiscardUrlFor(year, id),
        "Discard this receipt? Its photos are deleted for good.");

    // The shop is the one the receipt is saved with
    private async Task<ReceiptItemProducts> ProductsAsync(ReceiptItemsInput items, ReceiptDto receipt, string note, CancellationToken cancellationToken) => new(
        await catalogue.NamesAsync(items.Items.Select(item => item.Answer?.ProductId).OfType<Guid>(), cancellationToken),
        await purchases.KnownAsync(
            string.IsNullOrWhiteSpace(receipt.Reading?.Merchant) ? note : receipt.Reading.Merchant,
            [.. items.Items.Where(item => item.Answer is null).Select(item => item.Text)],
            cancellationToken),
        items.Choosing?.New is null ? [] : NewProductFormModel.OptionsOf(await catalogue.GroupsAsync(cancellationToken)),
        ReceiptCheckPageModel.ProductsUrl(receipt.Year, receipt.Id));

    private async Task<BudgetPaymentFormModel> FilledInAsync(int year, Guid id, Checked found, CancellationToken cancellationToken)
    {
        FilledInPaymentDto payment = found.Check.Payment;

        return await FormAsync(
            year,
            id,
            found,
            payment.Kind.ToString(),
            payment.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty,
            payment.Amount?.ToString("0.00", CultureInfo.InvariantCulture) ?? string.Empty,
            payment.MemberId.ToString(),
            payment.Note ?? string.Empty,
            ProposedSplits(found.Check),
            cancellationToken);
    }

    private static List<BudgetPaymentSplitInput> ProposedSplits(ReceiptCheckDto check)
    {
        IReadOnlyList<FilledInSplitDto> proposed = check.Payment.Splits;
        bool several = proposed.Count > 1;

        return AtLeastOne(
        [
            .. proposed.Select(split => new BudgetPaymentSplitInput(
                split.LineId is { } line
                    ? BudgetPaymentTarget.LineValue(line)
                    : split.CategoryId is { } category ? BudgetPaymentTarget.CategoryValue(category) : string.Empty,
                several ? split.Amount.ToString("0.00", CultureInfo.InvariantCulture) : string.Empty))
        ]);
    }

    private static List<BudgetPaymentSplitInput> SplitsIn(IFormCollection submitted)
    {
        string[] targets = [.. submitted["split-target"].Select(value => value ?? string.Empty)];
        string[] amounts = [.. submitted["split-amount"].Select(value => value ?? string.Empty)];

        return AtLeastOne(
        [
            .. targets.Select((target, index) => new BudgetPaymentSplitInput(target, index < amounts.Length ? amounts[index] : string.Empty))
        ]);
    }

    private static List<BudgetPaymentSplitInput> AtLeastOne(List<BudgetPaymentSplitInput> splits) =>
        splits.Count > 0 ? splits : [new BudgetPaymentSplitInput(string.Empty, string.Empty)];

    private async Task<BudgetPaymentFormModel> FormAsync(
        int year,
        Guid id,
        Checked found,
        string kind,
        string date,
        string amount,
        string member,
        string note,
        IReadOnlyList<BudgetPaymentSplitInput> splits,
        CancellationToken cancellationToken)
    {
        PlanDto plan = await plans.GetAsync(year, cancellationToken) ?? new PlanDto(year, []);
        IReadOnlyList<MemberDto> people = await members.ListAsync(cancellationToken);

        return new BudgetPaymentFormModel(
            year,
            1,
            ReceiptCheckPageModel.SaveUrl(year, id),
            ReceiptCheckPageModel.RefreshUrl(year, id),
            kind,
            date,
            amount,
            member,
            true,
            note,
            splits,
            BudgetPaymentsLoader.TargetsOf(plan),
            [.. people.Select(person => new MnlOption(person.Id.ToString(), person.DisplayName))],
            FormErrors.None,
            Receipt: new BudgetPaymentReceipt(
                found.Check.CouldntRead,
                found.Check.Messages,
                CloseUrl(year, found.Receipt.BudgetView),
                ReceiptsPresentation.SharedDiscount(found.Check),
                found.OwnSplits));
    }
}
