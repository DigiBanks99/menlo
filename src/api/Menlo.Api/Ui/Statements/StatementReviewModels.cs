using Menlo.Api.Ui.Budgets;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Statements.ValueObjects;
using Menlo.Ui.Components;
using System.Globalization;

namespace Menlo.Api.Ui.Statements;

/// <summary>
/// Which of a statement's rows its page shows, in its address as <c>?show=</c>.
/// </summary>
public enum StatementRowsShown
{
    /// <summary>Every row that still has to be decided.</summary>
    Waiting,

    /// <summary>The rows a member has to look at: no line, unread, or a balance that doesn't follow.</summary>
    Attention,

    /// <summary>The rows that are decided, without the ones another statement already held.</summary>
    Decided
}

/// <summary>
/// The state in a statement page's address.
/// </summary>
/// <param name="Id">The statement.</param>
/// <param name="Show">The rows it shows.</param>
public sealed record StatementQuery(Guid Id, StatementRowsShown Show = StatementRowsShown.Waiting)
{
    /// <summary>Reads the address. Anything it doesn't know shows the rows still to decide.</summary>
    public static StatementQuery From(Guid id, HttpRequest request) =>
        new(id, Enum.TryParse(request.Query["show"], ignoreCase: true, out StatementRowsShown show) && Enum.IsDefined(show) ? show : StatementRowsShown.Waiting);

    /// <summary>The page's address.</summary>
    public string Url() => Show == StatementRowsShown.Waiting
        ? StatementsUrls.Statement(Id)
        : $"{StatementsUrls.Statement(Id)}?show={Show.ToString().ToLowerInvariant()}";
}

/// <summary>
/// The region of the statement's page that reloads, and how requests on it are made. Saves wait for each other, because
/// each one carries the version the one before it left behind.
/// </summary>
internal static class StatementRegion
{
    /// <summary>The id of the region's element.</summary>
    public const string Id = "statement-review";

    /// <summary>The id of the field that holds the version of the statement shown.</summary>
    public const string VersionId = "statement-version";

    /// <summary>The field that names a row that waits for a suggestion.</summary>
    public const string WaitingField = "waiting";

    /// <summary>The field that says what Confirm would do, which is there while there is something to confirm.</summary>
    public const string TokenField = "token";

    /// <summary>The region's selector.</summary>
    public const string Selector = $"#{Id}";

    private const string Queue = $"{Selector}:queue all";

    /// <summary>Loads the region again when the statement changed as a whole.</summary>
    public static IReadOnlyDictionary<string, object> Reload(string url) => new Dictionary<string, object>
    {
        ["hx-get"] = url,
        ["hx-trigger"] = $"{UiEvents.StatementChanged} from:body",
        ["hx-select"] = Selector,
        ["hx-target"] = "this",
        ["hx-swap"] = "outerHTML"
    };

    /// <summary>Follows a link within the page by swapping the region.</summary>
    public static IReadOnlyDictionary<string, object> GoTo() => new Dictionary<string, object>
    {
        ["hx-target"] = Selector,
        ["hx-select"] = Selector,
        ["hx-swap"] = "outerHTML",
        ["hx-replace-url"] = "true",
        ["hx-sync"] = Queue
    };

    /// <summary>Confirms. A refusal swaps the region for the rows with what is wrong with them.</summary>
    public static IReadOnlyDictionary<string, object> Confirm(string url) => new Dictionary<string, object>
    {
        ["hx-post"] = url,
        ["hx-target"] = Selector,
        ["hx-swap"] = "outerHTML",
        ["hx-sync"] = Queue
    };

    /// <summary>
    /// Asks for new suggestions each time the server says something changed. It names the rows shown that wait for one, so
    /// a row that is being changed in its form is left alone. What the member does goes first: this gives way to it, since
    /// an answer that replaced the button they pressed would lose the press. Asking again on a timer makes up for that.
    /// </summary>
    public static IReadOnlyDictionary<string, object> Suggestions(string url) => new Dictionary<string, object>
    {
        ["hx-get"] = url,
        ["hx-trigger"] = "sse:count, every 10s",
        ["hx-target"] = "this",
        ["hx-swap"] = "outerHTML",
        ["hx-include"] = $"#{VersionId}, {Selector} [name='{TokenField}'], {Selector} [name='{WaitingField}']",
        ["hx-sync"] = $"{Selector}:abort"
    };

    /// <summary>Loads one row, or its form, in the row's place.</summary>
    public static IReadOnlyDictionary<string, object> Load(string rowId, string url) => new Dictionary<string, object>
    {
        ["hx-get"] = url,
        ["hx-target"] = $"#{rowId}",
        ["hx-swap"] = "outerHTML",
        ["hx-sync"] = Queue
    };

    /// <summary>Sends a choice for a row, and swaps the row for the answer.</summary>
    public static IReadOnlyDictionary<string, object> Send(string rowId, string url, string include = $"#{VersionId}") => new Dictionary<string, object>
    {
        ["hx-post"] = url,
        ["hx-target"] = $"#{rowId}",
        ["hx-swap"] = "outerHTML",
        ["hx-include"] = include,
        ["hx-sync"] = Queue
    };
}

/// <summary>
/// A choice a member makes with one click.
/// </summary>
/// <param name="Label">What the button says.</param>
/// <param name="Values">What it sends, as JSON.</param>
public sealed record StatementQuickChoice(string Label, string Values);

/// <summary>
/// One row of the review list.
/// </summary>
/// <param name="Position">Its place on the statement.</param>
/// <param name="Date">The date, or empty for an unread row.</param>
/// <param name="Description">The description or, for an unread row, the line as printed.</param>
/// <param name="Amount">The amount, or empty for an unread row.</param>
/// <param name="IsMoneyIn">Whether money came in.</param>
/// <param name="IsUnread">Whether the row couldn't be read.</param>
/// <param name="HasGap">Whether its balance doesn't follow from the row before.</param>
/// <param name="Outcome">What it will be, or was decided to be: "Groceries · Food". Null while nothing is known.</param>
/// <param name="Why">Why that is proposed, or null when the member chose it.</param>
/// <param name="Note">The payment's note, when it isn't the description.</param>
/// <param name="Problem">What stops the row, in words, or null.</param>
/// <param name="Lines">The lines to pick from when the row has none, or one the agent suggested, or empty.</param>
/// <param name="SuggestedLine">The line the agent suggested, as the picker's value, or null.</param>
/// <param name="IsWaiting">Whether the agent may still suggest a line.</param>
/// <param name="QuickChoices">The choices offered as buttons.</param>
/// <param name="SaveUrl">Where a choice is sent.</param>
/// <param name="ChangeUrl">Where the form that changes the row is, or null when it can't be changed.</param>
/// <param name="SeenUrl">Where an unread row is marked as seen, or null.</param>
public sealed record StatementRowModel(
    int Position,
    string Date,
    string Description,
    string Amount,
    bool IsMoneyIn,
    bool IsUnread,
    bool HasGap,
    string? Outcome,
    string? Why,
    string? Note,
    string? Problem,
    IReadOnlyList<MnlOption> Lines,
    string? SuggestedLine,
    bool IsWaiting,
    IReadOnlyList<StatementQuickChoice> QuickChoices,
    string SaveUrl,
    string? ChangeUrl,
    string? SeenUrl)
{
    /// <summary>Whether it is sent beside something else, to replace the row on the page.</summary>
    public bool IsOutOfBand { get; init; }

    /// <summary>What the line picker sends beside the line.</summary>
    public static string PickValues { get; } = $$"""{"{{StatementRowFormModel.WhatField}}":"{{StatementRowFormModel.PaymentValue}}"}""";

    /// <summary>The id of a row's element.</summary>
    public static string IdOf(int position) => $"statement-row-{position.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The id of the row's element.</summary>
    public string Id => IdOf(Position);
}

/// <summary>
/// The bar above the list: what confirming does, and what is left after it.
/// </summary>
/// <param name="Version">The version of the statement shown, which every save sends back.</param>
/// <param name="Token">What the member is shown, which Confirm sends back.</param>
/// <param name="ConfirmUrl">Where Confirm sends its request.</param>
/// <param name="ConfirmLabel">What it will do: "Record 41 payments, match 3, leave out 2". Null when no row is ready.</param>
/// <param name="Left">What still needs a decision after that, in words, or null for nothing.</param>
/// <param name="IsOutOfBand">Whether it is sent beside a row, to replace the one on the page.</param>
public sealed record StatementBarModel(string Version, string Token, string ConfirmUrl, string? ConfirmLabel, string? Left, bool IsOutOfBand = false);

/// <summary>
/// A saved row and the bar as it is after it.
/// </summary>
public sealed record StatementRowSavedModel(StatementRowModel Row, StatementBarModel Bar);

/// <summary>
/// What the page says about the agent's suggestions.
/// </summary>
/// <param name="Text">What it says.</param>
/// <param name="Url">Where new suggestions are asked for, or null when none are coming.</param>
public sealed record StatementSuggestingModel(string Text, string? Url);

/// <summary>
/// What is new since the page was shown: the rows with a suggested line, the bar, and whether more are coming.
/// </summary>
/// <param name="Suggesting">What the page says about the suggestions, or null for nothing.</param>
/// <param name="Rows">The rows.</param>
/// <param name="Bar">The bar.</param>
public sealed record StatementSuggestedModel(StatementSuggestingModel? Suggesting, IReadOnlyList<StatementRowModel> Rows, StatementBarModel Bar);

/// <summary>
/// A year's budget that rows of a statement can't go on yet.
/// </summary>
/// <param name="Text">What is missing.</param>
/// <param name="Link">What the link says.</param>
/// <param name="Url">The budget's address.</param>
public sealed record StatementBudgetGap(string Text, string Link, string Url);

/// <summary>
/// A statement's page.
/// </summary>
/// <param name="Url">The page's address.</param>
/// <param name="Member">Whose account it is.</param>
/// <param name="Layout">The kind of account.</param>
/// <param name="Period">The days it covers.</param>
/// <param name="PeriodForm">The form that asks for those days, or null when they are known.</param>
/// <param name="Unread">How many rows couldn't be read, in words, or null when all were.</param>
/// <param name="HasGaps">Whether a balance somewhere doesn't follow from the row before.</param>
/// <param name="Problem">Why a confirm was refused, or null.</param>
/// <param name="BudgetGaps">The budgets with nowhere to put some of the rows still to decide.</param>
/// <param name="Suggesting">What to say about the agent's suggestions, or null for nothing.</param>
/// <param name="Bar">What confirming does, or null when there is nothing to confirm yet or any more.</param>
/// <param name="Done">What was decided so far, in words, or null for nothing.</param>
/// <param name="IsFinished">Whether every row is decided.</param>
/// <param name="NotFoundUrl">Where the planned lines with no payment are, or null until the statement is finished.</param>
/// <param name="Show">The value of the filter that is on.</param>
/// <param name="Filters">The filters.</param>
/// <param name="Rows">The rows shown, in statement order.</param>
/// <param name="Empty">What to say when none are shown.</param>
/// <param name="DiscardUrl">Where Discard sends its request, or null when it can't be discarded any more.</param>
public sealed record StatementPageModel(
    string Url,
    string Member,
    string Layout,
    string Period,
    StatementPeriodFormModel? PeriodForm,
    string? Unread,
    bool HasGaps,
    string? Problem,
    IReadOnlyList<StatementBudgetGap> BudgetGaps,
    StatementSuggestingModel? Suggesting,
    StatementBarModel? Bar,
    string? Done,
    bool IsFinished,
    string? NotFoundUrl,
    string Show,
    IReadOnlyList<MnlSegment> Filters,
    IReadOnlyList<StatementRowModel> Rows,
    string Empty,
    string? DiscardUrl)
{
    /// <summary>The question Discard asks before it goes ahead.</summary>
    public const string DiscardConfirm = "Discard this statement? Its rows are deleted for good.";

    /// <summary>What to do with the rows.</summary>
    public const string Guide = "For each row, choose the line it belongs to, or press Not a payment. Then confirm the rows that are ready. The rest stay here for later.";

    /// <summary>What a gap means.</summary>
    public const string GapMessage = "Some balances don't follow from the row before. A row may be missing there.";

    /// <summary>What a finished statement says.</summary>
    public const string FinishedMessage = "Every row on this statement is decided.";
}

/// <summary>
/// The form that changes a row: what it is and, for a payment, its kind, note and splits. Every value is the text the
/// member typed.
/// </summary>
/// <param name="Row">The row as the list shows it.</param>
/// <param name="What">What it is: <see cref="PaymentValue"/>, <see cref="NotAPaymentValue"/>, or a payment it is the same as.</param>
/// <param name="Whats">The choices for that.</param>
/// <param name="Kind">The kind of payment.</param>
/// <param name="Note">The payment's note.</param>
/// <param name="Splits">Where the payment goes.</param>
/// <param name="Targets">The lines and categories to pick from.</param>
/// <param name="RefreshUrl">Where the form asks for itself again.</param>
/// <param name="CancelUrl">Where Cancel puts the row back.</param>
/// <param name="Errors">What is wrong with it.</param>
public sealed record StatementRowFormModel(
    StatementRowModel Row,
    string What,
    IReadOnlyList<MnlOption> Whats,
    string Kind,
    string Note,
    IReadOnlyList<BudgetPaymentSplitInput> Splits,
    IReadOnlyList<BudgetPaymentTarget> Targets,
    string RefreshUrl,
    string CancelUrl,
    FormErrors Errors)
{
    /// <summary>The form field for what the row is.</summary>
    public const string WhatField = "what";

    /// <summary>The form field for the kind of payment.</summary>
    public const string KindField = "kind";

    /// <summary>The form field for the note.</summary>
    public const string NoteField = "note";

    /// <summary>The form field for a split's line or category.</summary>
    public const string TargetField = "split-target";

    /// <summary>The form field for a split's amount.</summary>
    public const string AmountField = "split-amount";

    /// <summary>The form field that says the whole form was sent, not one of the row's own buttons.</summary>
    public const string EditingField = "editing";

    /// <summary>The value for a payment to record.</summary>
    public const string PaymentValue = "payment";

    /// <summary>The value for money that stays out of the budget.</summary>
    public const string NotAPaymentValue = "not-a-payment";

    private const string SamePrefix = "same:";

    /// <summary>The kinds money coming in can be. Money going out is always an expense.</summary>
    public static IReadOnlyList<MnlOption> Kinds { get; } =
    [
        new(nameof(PaymentKind.IncomePayment), "Income"),
        new(nameof(PaymentKind.Refund), "Refund")
    ];

    /// <summary>The value for the same money as a payment.</summary>
    public static string SameValue(Guid payment) => $"{SamePrefix}{payment}";

    /// <summary>What a one-click choice sends, as JSON.</summary>
    public static string ValuesOf(string what) => $$"""{"{{WhatField}}":"{{what}}"}""";

    /// <summary>Whether the row is a payment, so its kind, note and splits show.</summary>
    public bool IsPayment => What == PaymentValue;

    /// <summary>Whether the payment has more than one split, so each shows its own amount.</summary>
    public bool IsSplit => Splits.Count > 1;

    /// <summary>The lines and categories that suit the kind.</summary>
    public IReadOnlyList<MnlOption> Options => OptionsOf(Targets, Kind);

    /// <summary>Whether the year's budget has nothing the payment can go on.</summary>
    public bool HasNowhereToGo => Options.Count == 0;

    /// <summary>The ids of the form's controls start with this, so two open forms never share one.</summary>
    public string IdOf(string field) => $"{Row.Id}-{field}";

    /// <summary>The lines and then the categories that suit a kind.</summary>
    public static IReadOnlyList<MnlOption> OptionsOf(IReadOnlyList<BudgetPaymentTarget> targets, string kind)
    {
        PaymentKind suits = KindOf(kind);

        return
        [
            .. targets.Where(target => target.IsLine && target.Suits(suits)).Select(target => new MnlOption(target.Value, target.Label)),
            .. targets.Where(target => !target.IsLine && target.Suits(suits)).Select(target => new MnlOption(target.Value, StatementsPresentation.Unsorted(target.Label)))
        ];
    }

    /// <summary>The form after a change to it: the kind, or a split added or removed.</summary>
    public StatementRowFormModel Apply(string changed)
    {
        List<BudgetPaymentSplitInput> splits = [.. Splits];
        if (changed == "add-split")
        {
            splits.Add(new BudgetPaymentSplitInput(string.Empty, string.Empty));
        }
        else if (changed.StartsWith("remove-split-", StringComparison.Ordinal)
                 && int.TryParse(changed.AsSpan("remove-split-".Length), NumberStyles.None, CultureInfo.InvariantCulture, out int removed)
                 && splits.Count > 1
                 && removed < splits.Count)
        {
            splits.RemoveAt(removed);
        }

        // A line that doesn't suit the kind is picked again
        HashSet<string> suitable = [.. Options.Select(option => option.Value)];

        return this with { Splits = [.. splits.Select(split => suitable.Contains(split.Target) ? split : split with { Target = string.Empty })] };
    }

    /// <summary>The choice the form makes for an amount, or what is wrong with it. A payment may go without a line for now.</summary>
    public (StatementRowChoice? Choice, FormErrors Errors) ToChoice(Money amount)
    {
        FormErrors errors = FormErrors.None;
        if (What == NotAPaymentValue)
        {
            return (new StatementRowChoice.NotAPayment(), errors);
        }

        if (What.StartsWith(SamePrefix, StringComparison.Ordinal) && Guid.TryParse(What.AsSpan(SamePrefix.Length), out Guid same))
        {
            return (new StatementRowChoice.SameAs(new PaymentId(same)), errors);
        }

        if (!IsPayment)
        {
            return (null, errors.Add(WhatField, "Choose what this row is."));
        }

        if (Note.Trim().Length > Payment.MaxNoteLength)
        {
            errors.Add(NoteField, $"A note can't be longer than {Payment.MaxNoteLength} characters.");
        }

        List<StatementRowTarget> splits = [];
        foreach ((int index, BudgetPaymentSplitInput split) in Splits.Index())
        {
            Money part = amount;
            if (IsSplit)
            {
                if (BudgetPaymentFormModel.TryAmount(split.Amount, out decimal typed) && Money.Create(typed, amount.Currency) is { IsSuccess: true } money)
                {
                    part = money.Value;
                }
                else
                {
                    errors.Add($"{AmountField}-{index}", "Enter the split's amount.");
                }
            }

            string[] parts = split.Target.Split(':', 2);
            if (parts.Length == 2 && Guid.TryParse(parts[1], out Guid target))
            {
                splits.Add(parts[0] == "line"
                    ? new StatementRowTarget(new LineId(target), null, part)
                    : new StatementRowTarget(null, new CategoryId(target), part));
            }
            else if (IsSplit)
            {
                errors.Add($"{TargetField}-{index}", "Choose a line or a category.");
            }
        }

        string note = Note.Trim();
        return errors.IsValid
            ? (new StatementRowChoice.Payment(KindOf(Kind), note.Length == 0 ? null : note, splits), errors)
            : (null, errors);
    }

    private static PaymentKind KindOf(string kind) =>
        Enum.TryParse(kind, out PaymentKind parsed) && Enum.IsDefined(parsed) ? parsed : PaymentKind.ExpensePayment;
}
