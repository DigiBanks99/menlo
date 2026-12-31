using Menlo.Api.Budget;
using Menlo.Api.Ui.Purchases;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;
using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The line or category and month whose payments the budget page shows under it, as the query's <c>pay</c> reads
/// <c>{lineId}-{month}</c>, or <c>c.{categoryId}-{month}</c> for a category.
/// </summary>
/// <param name="Id">The line, or the category.</param>
/// <param name="Month">The month, from 1 to 12.</param>
/// <param name="IsCategory">Whether <paramref name="Id"/> is a category's.</param>
public sealed record BudgetPaymentsTarget(Guid Id, int Month, bool IsCategory = false)
{
    private const string CategoryPrefix = "c.";

    /// <summary>The query value that names the target.</summary>
    public string Value => $"{(IsCategory ? CategoryPrefix : string.Empty)}{Id}-{Month.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>Reads a query value; anything that isn't an ID and a month from 1 to 12 names nothing.</summary>
    public static BudgetPaymentsTarget? Parse(string? value)
    {
        int dash = value?.LastIndexOf('-') ?? -1;
        if (value is null || dash < 0)
        {
            return null;
        }

        bool category = value.StartsWith(CategoryPrefix, StringComparison.Ordinal);
        int start = category ? CategoryPrefix.Length : 0;

        return dash >= start
            && Guid.TryParse(value.AsSpan(start, dash - start), out Guid id)
            && int.TryParse(value.AsSpan(dash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int month)
            && month is >= 1 and <= 12
            ? new BudgetPaymentsTarget(id, month, category)
            : null;
    }
}

/// <summary>
/// One payment in the row under a line: the payment's share in that line and month.
/// </summary>
/// <param name="Id">The payment's ID.</param>
/// <param name="Date">The date, such as "12 Mar".</param>
/// <param name="Note">The note, or "No note".</param>
/// <param name="HasNote">Whether it has one.</param>
/// <param name="Member">Who made or received it.</param>
/// <param name="Share">The split's share, such as "R 100.00 of R 250.00", or just the amount when it is the whole payment.</param>
/// <param name="KindLabel">"Refund" or "Income" for a payment that isn't an expense, otherwise null.</param>
/// <param name="IsUnsorted">Whether the split is unsorted on a category.</param>
/// <param name="IsNothingThisMonth">Whether the payment says nothing was paid.</param>
/// <param name="ChangeUrl">Where Change loads the payment's form, or null for Nothing this month, which can only be removed.</param>
/// <param name="RemoveUrl">Where Remove deletes the payment, or null under a category, which only sorts.</param>
/// <param name="RemoveConfirm">What the confirm asks before the payment is removed.</param>
/// <param name="RowId">The row's id in the page, which closing the receipt goes back to.</param>
/// <param name="Items">How many items were bought, such as "6 items", or "Items not known". Null for income and Nothing this month.</param>
/// <param name="ItemsUrl">Where the receipt with the items opens, or null when they aren't known.</param>
/// <param name="DoesntAddUp">What the row says when the items don't add up to what was paid, or null when they do or aren't known.</param>
/// <param name="LineName">Under a category, the line the split is on; null for an unsorted split and under a line.</param>
/// <param name="SortUrl">Where Sort it loads the form that puts an unsorted split on a line; null for any other split.</param>
public sealed record BudgetPaymentItem(
    Guid Id,
    string Date,
    string Note,
    bool HasNote,
    string Member,
    string Share,
    string? KindLabel,
    bool IsUnsorted,
    bool IsNothingThisMonth,
    string? ChangeUrl,
    string? RemoveUrl,
    string? RemoveConfirm,
    string RowId,
    string? Items,
    string? ItemsUrl,
    string? DoesntAddUp,
    string? LineName = null,
    string? SortUrl = null)
{
    private const string ItemsNotKnown = "Items not known";

    /// <summary>The list for the payments a handler read, in a line's month.</summary>
    public static IReadOnlyList<BudgetPaymentItem> From(
        IEnumerable<MonthPaymentDto> payments,
        IReadOnlyDictionary<Guid, string> members,
        int year,
        Guid lineId,
        int month,
        string view) =>
    [
        .. payments.Select(payment => From(payment, members, year, lineId, month, view))
    ];

    /// <summary>The row for one payment, in a line's month. Its receipt closes back to the row in <paramref name="view"/>.</summary>
    public static BudgetPaymentItem From(
        MonthPaymentDto payment,
        IReadOnlyDictionary<Guid, string> members,
        int year,
        Guid lineId,
        int month,
        string view) =>
        new(
            payment.PaymentId,
            payment.Date.ToString("d MMM", CultureInfo.InvariantCulture),
            payment.IsNothingThisMonth ? "Nothing this month" : string.IsNullOrWhiteSpace(payment.Note) ? "No note" : payment.Note,
            !payment.IsNothingThisMonth && !string.IsNullOrWhiteSpace(payment.Note),
            members.GetValueOrDefault(payment.MemberId, "Someone"),
            payment.SplitAmount == payment.PaymentAmount
                ? MoneyFormat.Rand(payment.SplitAmount)
                : $"{MoneyFormat.Rand(payment.SplitAmount)} of {MoneyFormat.Rand(payment.PaymentAmount)}",
            payment.Kind switch { PaymentKind.Refund => "Refund", PaymentKind.IncomePayment => "Income", _ => null },
            payment.IsUnsorted,
            payment.IsNothingThisMonth,
            payment.IsNothingThisMonth ? null : $"/budgets/{year}/lines/{lineId}/months/{month.ToString(CultureInfo.InvariantCulture)}/payments/{payment.PaymentId}/change",
            $"/budgets/{year}/payments/{payment.PaymentId}",
            payment.IsNothingThisMonth
                ? "Remove Nothing this month? The month will show nothing recorded."
                : $"Remove this payment of {MoneyFormat.Rand(payment.PaymentAmount)}{(payment.Purchase is { } bought ? $" and its {ItemsText(bought.Items)}" : string.Empty)}? It can't be put back.",
            BudgetLinks.PaymentRow(payment.SplitId),
            payment switch
            {
                { Purchase: { } known } => ItemsText(known.Items),
                { IsNothingThisMonth: true } or { Kind: PaymentKind.IncomePayment } => null,
                _ => ItemsNotKnown
            },
            payment.Purchase is { } purchase ? PurchasesUrls.Receipt(purchase.Id, $"{view}#{BudgetLinks.PaymentRow(payment.SplitId)}") : null,
            PurchasesPresentation.DoesntAddUp(payment.Purchase?.Difference ?? 0m, payment.Kind == PaymentKind.Refund));

    private static string ItemsText(int count) => count == 1 ? "1 item" : $"{count.ToString(CultureInfo.InvariantCulture)} items";

    /// <summary>The row for a split under a category, in a month: its line, or Unsorted with Sort it. It is only sorted from here.</summary>
    public static BudgetPaymentItem ForCategory(
        MonthPaymentDto payment,
        IReadOnlyDictionary<Guid, string> members,
        IReadOnlyDictionary<Guid, string> lines,
        int year,
        Guid categoryId,
        int month,
        string view)
    {
        BudgetPaymentItem item = From(payment, members, year, categoryId, month, view);

        return item with
        {
            ChangeUrl = null,
            RemoveUrl = null,
            RemoveConfirm = null,
            LineName = payment.LineId is { } line ? lines.GetValueOrDefault(line, "A removed line") : null,
            SortUrl = payment.IsUnsorted ? $"{CategorySplitUrl(year, categoryId, month, payment)}/sort" : null
        };
    }

    /// <summary>The address of a split under a category's month, where its row is put back and its sort is saved.</summary>
    public static string CategorySplitUrl(int year, Guid categoryId, int month, MonthPaymentDto payment) =>
        CategorySplitUrl(year, categoryId, month, payment.PaymentId, payment.SplitId);

    /// <summary>The address of a split under a category's month, where its row is put back and its sort is saved.</summary>
    public static string CategorySplitUrl(int year, Guid categoryId, int month, Guid paymentId, Guid splitId) =>
        $"/budgets/{year}/categories/{categoryId}/months/{month.ToString(CultureInfo.InvariantCulture)}/payments/{paymentId}/splits/{splitId}";
}

/// <summary>
/// The form that sorts an unsorted split: a line in the split's category to put it on.
/// </summary>
/// <param name="Action">Where the form posts.</param>
/// <param name="CancelUrl">Where Cancel puts the split's row back.</param>
/// <param name="Summary">What the split is, such as "12 Mar · R 250.00".</param>
/// <param name="Lines">The lines in the category that suit the payment's kind.</param>
/// <param name="Line">The line picked, or empty.</param>
/// <param name="Errors">Why the form can't be saved.</param>
public sealed record BudgetPaymentSortModel(
    string Action,
    string CancelUrl,
    string Summary,
    IReadOnlyList<MnlOption> Lines,
    string Line,
    FormErrors Errors);

/// <summary>A line or a lowest-level category a split can be on, and the direction of the money it holds.</summary>
/// <param name="Value">"line:{id}" or "category:{id}", which the form sends.</param>
/// <param name="Label">What the select shows.</param>
/// <param name="IsIncome">Whether it holds income; a category with no lines holds either.</param>
/// <param name="IsLine">Whether it is a line; otherwise it is a category, for an unsorted split.</param>
/// <param name="AnyDirection">Whether a category with no lines suits either direction.</param>
public sealed record BudgetPaymentTarget(string Value, string Label, bool IsIncome, bool IsLine, bool AnyDirection = false)
{
    /// <summary>Whether the target suits a kind: expense payments and refunds go to expenses, income payments to income.</summary>
    public bool Suits(PaymentKind kind) => AnyDirection || (kind == PaymentKind.IncomePayment) == IsIncome;

    /// <summary>The select's value for a line.</summary>
    public static string LineValue(Guid id) => $"line:{id}";

    /// <summary>The select's value for a category.</summary>
    public static string CategoryValue(Guid id) => $"category:{id}";
}

/// <summary>
/// What a receipt adds to the payment form when the form checks one: the fields the agent couldn't read, the rule messages
/// above the splits, and where Close and Cancel go.
/// </summary>
/// <param name="CouldntRead">The fields the reading left empty: <c>amount</c>, <c>date</c> or <c>note</c>.</param>
/// <param name="Messages">What doesn't add up or stand right, in plain words.</param>
/// <param name="CloseUrl">Where Cancel goes back to.</param>
/// <param name="SharedDiscount">What the form says about a discount that was shared over the splits, or null when none was.</param>
/// <param name="OwnSplits">Whether the member changed a split, so the splits no longer follow the items and the amount.</param>
public sealed record BudgetPaymentReceipt(
    IReadOnlyList<string> CouldntRead,
    IReadOnlyList<string> Messages,
    string CloseUrl,
    string? SharedDiscount,
    bool OwnSplits = false)
{
    /// <summary>The ID of the form that checks a receipt. The receipt's items are outside it and belong to it by this ID.</summary>
    public const string FormId = "receipt-payment-form";

    /// <summary>The name of the field that carries the splits as they were proposed.</summary>
    public const string ProposedSplits = "proposed-splits";

    /// <summary>What the field holds once the splits are the member's own.</summary>
    public const string Own = "own";
}

/// <summary>One split of the form: where it goes and, when the payment has several, how much.</summary>
public sealed record BudgetPaymentSplitInput(string Target, string Amount);

/// <summary>
/// The payment form under a line: kind, date, amount, member, note and splits. Every value is the text the member
/// typed, so the form comes back as it was typed.
/// </summary>
public sealed record BudgetPaymentFormModel(
    int Year,
    int Month,
    string Action,
    string RefreshUrl,
    string Kind,
    string Date,
    string Amount,
    string Member,
    bool MemberPicked,
    string Note,
    IReadOnlyList<BudgetPaymentSplitInput> Splits,
    IReadOnlyList<BudgetPaymentTarget> Targets,
    IReadOnlyList<MnlOption> Members,
    FormErrors Errors,
    string? MatchedNote = null,
    Guid? PaymentId = null,
    string? CancelUrl = null,
    string? DuplicateWarning = null,
    string DateYear = "",
    BudgetPaymentReceipt? Receipt = null)
{
    /// <summary>What marks a field the agent couldn't read.</summary>
    public const string CouldntReadMark = "Couldn't read";

    /// <summary>
    /// "Couldn't read" for a field of a receipt that the reading left empty and that is still empty, otherwise null.
    /// The mark goes once the member fills the field in.
    /// </summary>
    /// <param name="field">The field: <c>amount</c>, <c>date</c> or <c>note</c>.</param>
    public string? CouldntReadFor(string field)
    {
        string value = field switch { "amount" => Amount, "date" => Date, _ => Note };

        return Receipt is { } receipt && receipt.CouldntRead.Contains(field) && string.IsNullOrWhiteSpace(value) ? CouldntReadMark : null;
    }

    /// <summary>The names of the form's controls.</summary>
    public const string Changed = "changed";

    /// <summary>The name of the button that saves a possible duplicate anyway.</summary>
    public const string SaveAnyway = "save-anyway";

    /// <summary>Whether the form changes a payment that is already recorded, instead of adding one.</summary>
    public bool IsChange => PaymentId is not null;

    /// <summary>The prefix of the controls' IDs, so a form for a payment and the form to add one never share an ID.</summary>
    public string IdPrefix => PaymentId is { } id ? $"budget-payment-{id:N}" : "budget-payment";

    /// <summary>The year the date is in, when a payment is being changed into another year than its budget's.</summary>
    public int? MovedToYear =>
        IsChange && DateOnly.TryParseExact(Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date) && date.Year != Year
            ? date.Year
            : null;

    /// <summary>The hint for a date in another year: its splits are emptied and picked again from that year's lines.</summary>
    public string? YearHint => MovedToYear is { } year
        ? $"The payment moves to {year}, so its splits are empty. Pick them again from {year}'s lines."
        : null;

    /// <summary>The kinds the form offers.</summary>
    public static IReadOnlyList<MnlOption> Kinds { get; } =
    [
        new(nameof(PaymentKind.ExpensePayment), "Expense"),
        new(nameof(PaymentKind.IncomePayment), "Income"),
        new(nameof(PaymentKind.Refund), "Refund")
    ];

    /// <summary>The kind, or the expense kind when it isn't one.</summary>
    public PaymentKind KindValue => Enum.TryParse(Kind, out PaymentKind kind) && Enum.IsDefined(kind) ? kind : PaymentKind.ExpensePayment;

    /// <summary>Whether the payment has more than one split, so each split shows its own amount.</summary>
    public bool IsSplit => Splits.Count > 1;

    /// <summary>The line and category choices that suit the kind, for a split's select: lines first, then categories.</summary>
    public IReadOnlyList<MnlOption> OptionsFor(BudgetPaymentSplitInput split) =>
    [
        .. Targets.Where(target => target.Suits(KindValue) && target.IsLine).Select(target => new MnlOption(target.Value, target.Label)),
        .. Targets.Where(target => target.Suits(KindValue) && !target.IsLine).Select(target => new MnlOption(target.Value, $"{target.Label} (unsorted)"))
    ];

    /// <summary>
    /// The splits in the form as one text, or that they are the member's own. The form sends it back, so splits that no longer
    /// match it were changed by the member.
    /// </summary>
    public string ProposedSplits => Receipt is { OwnSplits: true }
        ? BudgetPaymentReceipt.Own
        : TextOf(Splits.Select(split => OptionsFor(split).Any(option => option.Value == split.Target) ? split : split with { Target = string.Empty }));

    /// <summary>Splits as one text, to compare them with the ones that were proposed.</summary>
    public static string TextOf(IEnumerable<BudgetPaymentSplitInput> splits) => string.Join('|', splits.Select(split => $"{split.Target}={split.Amount}"));

    /// <summary>The message under the note when its line was picked from an earlier payment.</summary>
    public string? MatchedMessage => MatchedNote is null ? null : $"Picked from your last payment at \"{MatchedNote}\".";

    /// <summary>The form's input as a payment to record, or the errors that stop it.</summary>
    public (RecordPaymentRequest? Request, FormErrors Errors) ToRequest(bool saveAnyway = false)
    {
        FormErrors errors = FormErrors.None;

        if (!DateOnly.TryParseExact(Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date))
        {
            errors.Add("date", "Choose the date of the payment.");
        }

        if (!TryAmount(Amount, out decimal amount))
        {
            errors.Add("amount", "Enter the amount, such as 250.00.");
        }

        List<PaymentSplitRequest> splits = [];
        for (int index = 0; index < Splits.Count; index++)
        {
            BudgetPaymentSplitInput split = Splits[index];
            decimal splitAmount = amount;
            if (IsSplit && !TryAmount(split.Amount, out splitAmount))
            {
                errors.Add($"split-amount-{index}", "Enter the split's amount.");
            }

            string[] parts = split.Target.Split(':', 2);
            if (parts.Length != 2 || !Guid.TryParse(parts[1], out Guid id))
            {
                errors.Add($"split-target-{index}", "Choose a line or a category.");
            }
            else
            {
                splits.Add(parts[0] == "line"
                    ? new PaymentSplitRequest(id, null, splitAmount)
                    : new PaymentSplitRequest(null, id, splitAmount));
            }
        }

        if (!errors.IsValid)
        {
            return (null, errors);
        }

        Guid? member = Guid.TryParse(Member, out Guid parsed) ? parsed : null;
        return (new RecordPaymentRequest(KindValue, date, amount, member, Note, splits, saveAnyway), errors);
    }

    /// <summary>Reads an amount the way a person types it: with a point or a comma, and spaces ignored.</summary>
    public static bool TryAmount(string text, out decimal amount) =>
        decimal.TryParse(text.Replace(" ", string.Empty).Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount);
}

/// <summary>
/// The row under a line or a category that holds a month's payments: the payments, and under a line the form to add one
/// and Nothing this month.
/// </summary>
/// <param name="Year">The budget's year.</param>
/// <param name="Id">The line, or the category.</param>
/// <param name="IsCategory">Whether the row is under a category, whose payments are only sorted.</param>
/// <param name="Month">The month, from 1 to 12.</param>
/// <param name="Title">"Payments in March", for the heading.</param>
/// <param name="LineName">The line's or the category's name.</param>
/// <param name="Items">The month's payments, oldest first.</param>
/// <param name="CloseUrl">The page's address with the row closed.</param>
/// <param name="NothingUrl">Where Nothing this month posts, or null when something is already recorded.</param>
/// <param name="Form">The form to add a payment; null under a category.</param>
public sealed record BudgetPaymentsModel(
    int Year,
    Guid Id,
    bool IsCategory,
    int Month,
    string Title,
    string LineName,
    IReadOnlyList<BudgetPaymentItem> Items,
    string CloseUrl,
    string? NothingUrl,
    BudgetPaymentFormModel? Form)
{
    /// <summary>Whether the month has no payments yet.</summary>
    public bool IsEmpty => Items.Count == 0;
}
