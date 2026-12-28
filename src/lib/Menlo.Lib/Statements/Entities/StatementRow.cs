using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Statements.Enums;
using Menlo.Lib.Statements.Errors;
using Menlo.Lib.Statements.ValueObjects;

namespace Menlo.Lib.Statements.Entities;

/// <summary>
/// One row of a statement, in the order the statement prints it. A row that couldn't be read holds only its text.
/// </summary>
public sealed class StatementRow
{
    private readonly List<StatementRowSplit> _splits = [];

    /// <summary>The longest text a row keeps.</summary>
    public const int MaxTextLength = 500;

    // For EF Core
    private StatementRow(StatementId statementId, int position, bool isRead, string text)
    {
        StatementId = statementId;
        Position = position;
        IsRead = isRead;
        Text = text;
    }

    /// <summary>Gets the statement this row is on.</summary>
    public StatementId StatementId { get; }

    /// <summary>Gets the row's place on the statement, from 1.</summary>
    public int Position { get; }

    /// <summary>Gets whether the row was understood. When it wasn't, only <see cref="Text"/> is set.</summary>
    public bool IsRead { get; }

    /// <summary>Gets the row's description or, for an unread row, the whole line as read.</summary>
    public string Text { get; }

    /// <summary>Gets the month the statement prints, or null for an unread row.</summary>
    public int? Month { get; private init; }

    /// <summary>Gets the day of the month the statement prints, or null for an unread row.</summary>
    public int? Day { get; private init; }

    /// <summary>Gets the row's date, or null for an unread row or while the days the statement covers aren't known.</summary>
    public DateOnly? Date { get; private set; }

    /// <summary>Gets the amount, above zero, or null for an unread row.</summary>
    public Money? Amount { get; private init; }

    /// <summary>Gets which way the money went, or null for an unread row.</summary>
    public StatementDirection? Direction { get; private init; }

    /// <summary>Gets the balance after the row, negative when overdrawn. Null for an unread row and on a credit card.</summary>
    public Money? BalanceAfter { get; private init; }

    /// <summary>
    /// Gets whether the balance is the one before it with this row's amount added or taken off. Null when there is
    /// nothing to compare: the first row, an unread row, or a credit card.
    /// </summary>
    public bool? BalanceFollows { get; private init; }

    /// <summary>Gets the day and month the statement prints, or null for an unread row.</summary>
    public MonthAndDay? PrintedDay => Month is { } month && Day is { } day ? new MonthAndDay(month, day) : null;

    /// <summary>Gets the merchant its description names, or null for an unread row.</summary>
    public MerchantKey? Merchant { get; private init; }

    /// <summary>Gets what was decided about the row.</summary>
    public StatementRowDecision Decision { get; private set; }

    /// <summary>
    /// Gets what the member chose before confirming, or null while they have chosen nothing and once the row is decided:
    /// <see cref="StatementRowDecision.Payment"/>, <see cref="StatementRowDecision.Matched"/> or
    /// <see cref="StatementRowDecision.NotAPayment"/>.
    /// </summary>
    public StatementRowDecision? Chosen { get; private set; }

    /// <summary>Gets the kind of payment chosen or confirmed, or null when it isn't one.</summary>
    public PaymentKind? Kind { get; private set; }

    /// <summary>Gets the note chosen or confirmed for the payment, or null when there is none.</summary>
    public string? Note { get; private set; }

    /// <summary>
    /// Gets the payment that was recorded for the row, or the one typed in by hand that is the same money. It stays when
    /// that payment is removed later: the row has been decided.
    /// </summary>
    public PaymentId? PaymentId { get; private set; }

    /// <summary>Gets where the payment goes, as chosen or confirmed. Empty while no line is chosen.</summary>
    public IReadOnlyList<StatementRowSplit> Splits => _splits.AsReadOnly();

    /// <summary>
    /// Gets the line the agent suggests, or null when it has none. It is separate from what a member chose, and is gone once
    /// they choose or confirm.
    /// </summary>
    public LineId? SuggestedLineId { get; private set; }

    /// <summary>Gets whether the agent was asked about the row's merchant. It isn't asked again, even when it wasn't sure.</summary>
    public bool WasAskedAbout { get; private set; }

    /// <summary>Gets whether nothing is left to decide about the row.</summary>
    public bool IsDecided => Decision != StatementRowDecision.Undecided;

    /// <summary>Gets whether a member confirmed what a row that could be read is.</summary>
    public bool IsConfirmed => IsRead
        && Decision is StatementRowDecision.Payment or StatementRowDecision.Matched or StatementRowDecision.NotAPayment;

    /// <summary>Gets what makes the row the same as another, or null for an unread row or one with no date yet.</summary>
    public AlikeRows? Alike => Date is { } date && Direction is { } direction && Amount is { } amount && Merchant is { } merchant
        ? new AlikeRows(date, direction, amount, merchant)
        : null;

    /// <summary>Gets what the member chose, or null while they have chosen nothing.</summary>
    public StatementRowChoice? Choice => Chosen switch
    {
        StatementRowDecision.Payment => Payment,
        StatementRowDecision.Matched when PaymentId is { } payment => new StatementRowChoice.SameAs(payment),
        StatementRowDecision.NotAPayment => new StatementRowChoice.NotAPayment(),
        _ => null
    };

    /// <summary>Gets the payment chosen or confirmed for the row, or null when it isn't one.</summary>
    public StatementRowChoice.Payment? Payment => Kind is { } kind
        ? new StatementRowChoice.Payment(kind, Note, [.. _splits.OrderBy(split => split.Ordinal).Select(split => new StatementRowTarget(split.LineId, split.CategoryId, split.Amount))])
        : null;

    internal UnitResult<StatementError> Choose(StatementRowChoice choice)
    {
        if (WhyClosed() is { } closed)
        {
            return closed;
        }

        if (choice is StatementRowChoice.Payment payment && !Suits(payment.Kind))
        {
            return new StatementRowKindError();
        }

        Keep(choice as StatementRowChoice.Payment, (choice as StatementRowChoice.SameAs)?.PaymentId);
        Chosen = choice switch
        {
            StatementRowChoice.Payment => StatementRowDecision.Payment,
            StatementRowChoice.SameAs => StatementRowDecision.Matched,
            _ => StatementRowDecision.NotAPayment
        };
        return UnitResult.Success<StatementError>();
    }

    internal UnitResult<StatementError> Confirm(StatementRowDecision decision, StatementRowChoice.Payment? payment, PaymentId? paymentId)
    {
        if (WhyClosed() is { } closed)
        {
            return closed;
        }

        Keep(payment, paymentId);
        Chosen = null;
        Decision = decision;
        return UnitResult.Success<StatementError>();
    }

    internal UnitResult<StatementError> MarkSeen()
    {
        if (IsRead || IsDecided)
        {
            return new StatementRowDecidedError();
        }

        Decision = StatementRowDecision.NotAPayment;
        return UnitResult.Success<StatementError>();
    }

    internal void SetAside(bool imported)
    {
        if (imported)
        {
            Keep(null, null);
            Chosen = null;
        }

        Decision = imported ? StatementRowDecision.AlreadyImported : StatementRowDecision.Undecided;
    }

    /// <summary>Whether a kind of payment moves money the way the row does.</summary>
    /// <param name="kind">The kind of payment.</param>
    public bool Suits(PaymentKind kind) => (Direction == StatementDirection.MoneyOut) == (kind == PaymentKind.ExpensePayment);

    // A choice made while the agent was still working stands
    internal void Suggest(LineId? line)
    {
        WasAskedAbout = true;
        if (WhyClosed() is null && Chosen is null)
        {
            SuggestedLineId = line;
        }
    }

    private StatementError? WhyClosed() => this switch
    {
        { IsDecided: true } or { IsRead: false } => new StatementRowDecidedError(),
        { Date: null } => new StatementHasNoDaysError(),
        _ => null
    };

    private void Keep(StatementRowChoice.Payment? payment, PaymentId? paymentId)
    {
        Kind = payment?.Kind;
        Note = payment?.Note;
        PaymentId = paymentId;
        SuggestedLineId = null;

        // Splits that stay are changed where they are, because a row's splits are keyed by their place
        IReadOnlyList<StatementRowTarget> targets = payment?.Splits ?? [];
        _splits.RemoveAll(split => split.Ordinal > targets.Count);
        foreach ((int index, StatementRowTarget target) in targets.Index())
        {
            if (_splits.Find(split => split.Ordinal == index + 1) is { } split)
            {
                split.MoveTo(target);
            }
            else
            {
                _splits.Add(StatementRowSplit.For(this, index + 1, target));
            }
        }
    }

    internal static StatementRow From(StatementId statementId, int position, ReadStatementRow row, Money? balanceBefore) => row switch
    {
        ReadStatementRow.Read read => FromRead(statementId, position, read, balanceBefore),
        ReadStatementRow.Unread unread => new StatementRow(statementId, position, isRead: false, Shorten(unread.Text)),
        _ => throw new ArgumentOutOfRangeException(nameof(row))
    };

    internal void DateIn(StatementPeriod period) => Date = PrintedDay is { } day ? period.DateOf(day) : null;

    private static StatementRow FromRead(StatementId statementId, int position, ReadStatementRow.Read read, Money? balanceBefore)
    {
        (StatementDirection direction, bool? follows) = CheckBalance(read, balanceBefore);

        return new StatementRow(statementId, position, isRead: true, Shorten(read.Description))
        {
            Month = read.Day.Month,
            Day = read.Day.Day,
            Amount = read.Amount,
            Direction = direction,
            Merchant = MerchantKey.Of(read.Description),
            BalanceAfter = read.BalanceAfter,
            BalanceFollows = follows
        };
    }

    // The balance decides the direction when it moved by the amount. A statement that marks the row the other way is
    // still flagged, because one of the two was misread
    private static (StatementDirection Direction, bool? Follows) CheckBalance(ReadStatementRow.Read read, Money? balanceBefore)
    {
        if (read.BalanceAfter is not { } after || balanceBefore is not { } before)
        {
            return (read.Direction, null);
        }

        decimal moved = after.Amount - before.Amount;
        if (Math.Abs(moved) != read.Amount.Amount)
        {
            return (read.Direction, false);
        }

        StatementDirection direction = moved > 0 ? StatementDirection.MoneyIn : StatementDirection.MoneyOut;
        return (direction, direction == read.Direction);
    }

    private static string Shorten(string text) => text.Length <= MaxTextLength ? text : text[..MaxTextLength];
}
