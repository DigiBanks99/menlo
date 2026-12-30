using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Receipts;
using Menlo.Api.Ui.Budgets;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget.Entities;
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
    MemberHandlers members)
{
    /// <summary>The check page for a receipt, or why it can't be checked: it isn't in the year, or it hasn't been read.</summary>
    public async Task<Result<ReceiptCheckPageModel, ReceiptError>> LoadAsync(int year, Guid id, CancellationToken cancellationToken)
    {
        Result<Checked, ReceiptError> found = await FindAsync(year, id, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        BudgetPaymentFormModel form = await FilledInAsync(year, id, found.Value, cancellationToken);

        return PageOf(year, id, found.Value, form);
    }

    /// <summary>The page again around a form as the member left it, for the form's refreshes and refusals.</summary>
    public async Task<Result<ReceiptCheckPageModel, ReceiptError>> ReloadAsync(
        int year,
        Guid id,
        IFormCollection submitted,
        CancellationToken cancellationToken)
    {
        Result<Checked, ReceiptError> found = await FindAsync(year, id, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        BudgetPaymentFormModel form = await ReadFormAsync(year, id, found.Value, submitted, cancellationToken);

        return PageOf(year, id, found.Value, form);
    }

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

    private sealed record Checked(ReceiptDto Receipt, ReceiptCheckDto Check);

    private async Task<Result<Checked, ReceiptError>> FindAsync(int year, Guid id, CancellationToken cancellationToken)
    {
        Result<ReceiptCheckDto, ReceiptError> check = await receipts.CheckAsync(year, id, cancellationToken);
        if (check.IsFailure)
        {
            return check.Error;
        }

        return await receipts.GetAsync(year, id, cancellationToken) is { } receipt
            ? new Checked(receipt, check.Value)
            : new ReceiptNotFoundError(year, id);
    }

    private static ReceiptCheckPageModel PageOf(int year, Guid id, Checked found, BudgetPaymentFormModel form) => new(
        form,
        ReceiptCheckPageModel.PhotosOf(year, id, found.Receipt.Photos),
        found.Receipt.Status == "CouldntRead",
        ReceiptsPresentation.Taken(found.Receipt.TakenAt),
        found.Receipt.BudgetView,
        CloseUrl(year, found.Receipt.BudgetView),
        ReceiptCheckPageModel.DiscardUrlFor(year, id),
        "Discard this receipt? Its photos are deleted for good.");

    private async Task<BudgetPaymentFormModel> FilledInAsync(int year, Guid id, Checked found, CancellationToken cancellationToken)
    {
        FilledInPaymentDto payment = found.Check.Payment;
        bool several = payment.Splits.Count > 1;
        List<BudgetPaymentSplitInput> splits =
        [
            .. payment.Splits.Select(split => new BudgetPaymentSplitInput(
                split.LineId is { } line
                    ? BudgetPaymentTarget.LineValue(line)
                    : split.CategoryId is { } category ? BudgetPaymentTarget.CategoryValue(category) : string.Empty,
                several ? split.Amount.ToString("0.00", CultureInfo.InvariantCulture) : string.Empty))
        ];
        if (splits.Count == 0)
        {
            splits.Add(new BudgetPaymentSplitInput(string.Empty, string.Empty));
        }

        return await FormAsync(
            year,
            id,
            found,
            payment.Kind.ToString(),
            payment.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty,
            payment.Amount?.ToString("0.00", CultureInfo.InvariantCulture) ?? string.Empty,
            payment.MemberId.ToString(),
            payment.Note ?? string.Empty,
            splits,
            cancellationToken);
    }

    private async Task<BudgetPaymentFormModel> ReadFormAsync(
        int year,
        Guid id,
        Checked found,
        IFormCollection submitted,
        CancellationToken cancellationToken)
    {
        string[] targets = [.. submitted["split-target"].Select(value => value ?? string.Empty)];
        string[] amounts = [.. submitted["split-amount"].Select(value => value ?? string.Empty)];
        List<BudgetPaymentSplitInput> splits =
        [
            .. targets.Select((target, index) => new BudgetPaymentSplitInput(target, index < amounts.Length ? amounts[index] : string.Empty))
        ];
        if (splits.Count == 0)
        {
            splits.Add(new BudgetPaymentSplitInput(string.Empty, string.Empty));
        }

        return await FormAsync(
            year,
            id,
            found,
            submitted["kind"].ToString(),
            submitted["date"].ToString(),
            submitted["amount"].ToString(),
            submitted["member"].ToString(),
            submitted["note"].ToString(),
            splits,
            cancellationToken);
    }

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
                ReceiptsPresentation.SharedDiscount(found.Check)));
    }
}
