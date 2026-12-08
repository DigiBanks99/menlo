using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Enums;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// Aggregate root for money the household paid, received or got back on one date: an expense payment, an income
/// payment or a refund, made or received by one member and split across one or more budget lines, or left unsorted on
/// a category. A payment belongs to the budget of its date's year. It is not soft-deleted: removing it deletes it for
/// good. R0 comes only from Nothing this month.
/// </summary>
public sealed class Payment : IAggregateRoot<PaymentId>, IHasDomainEvents, IAuditable
{
    /// <summary>The longest note a payment can have.</summary>
    public const int MaxNoteLength = 500;

    /// <summary>The currency every payment is in.</summary>
    public const string Currency = "ZAR";

    private readonly List<IDomainEvent> _domainEvents = [];
    private readonly List<PaymentSplit> _splits = [];

    /// <summary>
    /// Private constructor for EF Core hydration.
    /// </summary>
    private Payment(
        PaymentId id,
        BudgetId budgetId,
        PaymentKind kind,
        DateOnly date,
        Money amount,
        UserId memberId,
        string? note,
        UserId? createdBy,
        DateTimeOffset? createdAt,
        UserId? modifiedBy,
        DateTimeOffset? modifiedAt)
    {
        Id = id;
        BudgetId = budgetId;
        Kind = kind;
        Date = date;
        Amount = amount;
        MemberId = memberId;
        Note = note;
        CreatedBy = createdBy;
        CreatedAt = createdAt;
        ModifiedBy = modifiedBy;
        ModifiedAt = modifiedAt;
    }

    /// <summary>
    /// Gets the unique identifier for this payment.
    /// </summary>
    public PaymentId Id { get; }

    /// <summary>
    /// Gets the ID of the budget this payment belongs to, the one for its date's year.
    /// </summary>
    public BudgetId BudgetId { get; }

    /// <summary>
    /// Gets what the payment is.
    /// </summary>
    public PaymentKind Kind { get; private set; }

    /// <summary>
    /// Gets the date of the payment.
    /// </summary>
    public DateOnly Date { get; private set; }

    /// <summary>
    /// Gets the payment's amount, the sum of its splits.
    /// </summary>
    public Money Amount { get; private set; }

    /// <summary>
    /// Gets the one household member who made or received the payment.
    /// </summary>
    public UserId MemberId { get; private set; }

    /// <summary>
    /// Gets the payment's note, such as the merchant, or <see langword="null"/> when it has none.
    /// </summary>
    public string? Note { get; private set; }

    /// <summary>
    /// Gets whether this is Nothing this month: an R0 payment that says nothing was paid on a line in a month, so the
    /// line's plan no longer stands in.
    /// </summary>
    public bool IsNothingThisMonth => Amount.Amount == 0;

    /// <summary>
    /// Gets the payment's splits.
    /// </summary>
    public IReadOnlyList<PaymentSplit> Splits => _splits.AsReadOnly();

    /// <inheritdoc />
    public UserId? CreatedBy { get; private set; }

    /// <inheritdoc />
    public DateTimeOffset? CreatedAt { get; private set; }

    /// <inheritdoc />
    public UserId? ModifiedBy { get; private set; }

    /// <inheritdoc />
    public DateTimeOffset? ModifiedAt { get; private set; }

    /// <inheritdoc />
    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    /// <summary>
    /// Records a payment on a budget. The budget must be the one for the payment's date's year, and the payment's
    /// splits must be on its lines and categories.
    /// </summary>
    /// <param name="budget">The budget for the payment's date's year, loaded with its categories and lines.</param>
    /// <param name="payment">What to record.</param>
    /// <returns>The new payment, or the first rule it breaks: its kind or date doesn't fit the budget, its amount or a
    /// split's isn't above R0 or not in rands, it has no splits or they don't add up, or a split's line or category
    /// doesn't suit it.</returns>
    public static Result<Payment, PaymentError> Record(Budget budget, NewPayment payment)
    {
        if (payment.Kind is not { } kind || !Enum.IsDefined(kind))
        {
            return new InvalidPaymentKindError();
        }

        if (payment.Date.Year != budget.Year)
        {
            return new PaymentDateNotInBudgetYearError(budget.Year);
        }

        if (!IsAboveZeroInRands(payment.Amount))
        {
            return new InvalidPaymentAmountError();
        }

        string? note = payment.Note?.Trim();
        if (note is { Length: > MaxNoteLength })
        {
            return new InvalidPaymentNoteError();
        }

        if (payment.Splits.Count == 0)
        {
            return new PaymentNeedsSplitsError();
        }

        foreach (NewPaymentSplit split in payment.Splits)
        {
            if (SplitProblem(budget, kind, split) is { } problem)
            {
                return problem;
            }
        }

        decimal splitsTotal = payment.Splits.Sum(split => split.Amount.Amount);
        if (splitsTotal != payment.Amount.Amount)
        {
            return new SplitsDoNotAddUpError(payment.Amount.Amount, splitsTotal);
        }

        Payment recorded = new(
            id: PaymentId.NewId(),
            budgetId: budget.Id,
            kind: kind,
            date: payment.Date,
            amount: payment.Amount,
            memberId: payment.Member,
            note: string.IsNullOrEmpty(note) ? null : note,
            createdBy: null,
            createdAt: null,
            modifiedBy: null,
            modifiedAt: null);

        recorded._splits.AddRange(payment.Splits.Select(split =>
            PaymentSplit.Create(recorded.Id, split.LineId, split.CategoryId, split.Amount)));
        recorded.AddDomainEvent(new PaymentRecordedEvent(budget.Id, recorded.Id, kind, recorded.Date, recorded.Amount));

        return recorded;
    }

    /// <summary>
    /// Records Nothing this month for a line: an R0 payment with one split on the line, dated the 1st of the month,
    /// whose kind matches the line. It is only for a line with nothing else recorded in the month, which is stored
    /// elsewhere than the budget, so the caller says whether something is.
    /// </summary>
    /// <param name="budget">The budget the line belongs to, loaded with its lines.</param>
    /// <param name="lineId">The line nothing was paid on.</param>
    /// <param name="month">The month, 1 to 12, of the budget's year.</param>
    /// <param name="member">The member saying so, the signed-in member.</param>
    /// <param name="somethingRecorded">Whether a payment is already recorded on the line in that month. It must count
    /// an existing Nothing this month too (an R0 split), so Nothing can't be recorded twice. The handler that records it
    /// (Task 777) computes it from the splits on that line and month.</param>
    /// <returns>The new payment, or why it can't be recorded: the month isn't one of the twelve, the line isn't in the
    /// budget or takes no payments, or something is already recorded on it that month.</returns>
    public static Result<Payment, PaymentError> RecordNothingThisMonth(
        Budget budget,
        LineId lineId,
        int month,
        UserId member,
        bool somethingRecorded)
    {
        if (month is < 1 or > 12)
        {
            return new InvalidPaymentMonthError(month);
        }

        Line? line = budget.Lines.FirstOrDefault(l => l.Id == lineId);
        if (line is null)
        {
            return new PaymentLineNotFoundError(lineId);
        }

        if (!line.TakesPayments)
        {
            return new LineTakesNoPaymentsError(lineId);
        }

        if (somethingRecorded)
        {
            return new NothingThisMonthNotAllowedError(lineId, month);
        }

        PaymentKind kind = line.Direction == LineDirection.Income ? PaymentKind.IncomePayment : PaymentKind.ExpensePayment;
        Money nothing = Money.Zero(Currency);
        Payment recorded = new(
            id: PaymentId.NewId(),
            budgetId: budget.Id,
            kind: kind,
            date: new DateOnly(budget.Year, month, 1),
            amount: nothing,
            memberId: member,
            note: null,
            createdBy: null,
            createdAt: null,
            modifiedBy: null,
            modifiedAt: null);

        recorded._splits.Add(PaymentSplit.Create(recorded.Id, lineId, categoryId: null, nothing));
        recorded.AddDomainEvent(new PaymentRecordedEvent(budget.Id, recorded.Id, kind, recorded.Date, nothing));

        return recorded;
    }

    /// <inheritdoc />
    public void AddDomainEvent<TEvent>(TEvent domainEvent) where TEvent : IDomainEvent
    {
        _domainEvents.Add(domainEvent);
    }

    /// <inheritdoc />
    public void ClearDomainEvents()
    {
        _domainEvents.Clear();
    }

    /// <inheritdoc />
    public void Audit(IAuditStampFactory factory, AuditOperation operation)
    {
        AuditStamp stamp = factory.CreateStamp();
        if (operation == AuditOperation.Create)
        {
            CreatedBy = stamp.ActorId;
            CreatedAt = stamp.Timestamp;
        }

        ModifiedBy = stamp.ActorId;
        ModifiedAt = stamp.Timestamp;
    }

    private static bool IsAboveZeroInRands(Money amount) =>
        amount.Amount > 0 && amount.IsWithinStoredRange && string.Equals(amount.Currency, Currency, StringComparison.Ordinal);

    private static PaymentError? SplitProblem(Budget budget, PaymentKind kind, NewPaymentSplit split)
    {
        if (split.LineId is null == split.CategoryId is null)
        {
            return new InvalidSplitTargetError();
        }

        if (!IsAboveZeroInRands(split.Amount))
        {
            return new InvalidPaymentAmountError();
        }

        LineDirection direction = kind == PaymentKind.IncomePayment ? LineDirection.Income : LineDirection.Expense;

        if (split.LineId is { } lineId)
        {
            Line? line = budget.Lines.FirstOrDefault(l => l.Id == lineId);
            if (line is null)
            {
                return new PaymentLineNotFoundError(lineId);
            }

            if (!line.TakesPayments)
            {
                return new LineTakesNoPaymentsError(lineId);
            }

            return line.Direction == direction ? null : new PaymentKindDoesNotSuitLineError(lineId, kind);
        }

        CategoryId categoryId = split.CategoryId!.Value;
        if (budget.FindCategory(categoryId) is null)
        {
            return new PaymentCategoryNotFoundError(categoryId);
        }

        if (!budget.IsLowestLevel(categoryId))
        {
            return new UnsortedCategoryNotLowestLevelError(categoryId);
        }

        // It suits when it holds lines of the payment's kind, or none of the other kind
        List<Line> lines = [.. budget.Lines.Where(l => l.CategoryId == categoryId)];
        bool suits = lines.Exists(l => l.Direction == direction) || !lines.Exists(l => l.Direction != direction);

        return suits ? null : new UnsortedCategoryKindMismatchError(categoryId, kind);
    }
}
