using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Statements.ValueObjects;

/// <summary>
/// What a statement's row is said to be: a <see cref="Payment"/> to record, the <see cref="SameAs"/> money as a payment
/// typed in by hand, or <see cref="NotAPayment"/>.
/// </summary>
public abstract record StatementRowChoice
{
    private StatementRowChoice()
    {
    }

    /// <summary>
    /// A payment to record.
    /// </summary>
    /// <param name="Kind">The kind of payment.</param>
    /// <param name="Note">Its note, or null for none.</param>
    /// <param name="Splits">Where it goes. Empty while no line is chosen.</param>
    public sealed record Payment(PaymentKind Kind, string? Note, IReadOnlyList<StatementRowTarget> Splits) : StatementRowChoice;

    /// <summary>
    /// The same money as a payment typed in by hand.
    /// </summary>
    /// <param name="PaymentId">That payment.</param>
    public sealed record SameAs(PaymentId PaymentId) : StatementRowChoice;

    /// <summary>
    /// Money that stays out of the budget, such as a move between the household's own accounts.
    /// </summary>
    public sealed record NotAPayment : StatementRowChoice;
}

/// <summary>
/// Where part of a row's payment goes: a line, or a category while no line fits.
/// </summary>
/// <param name="LineId">The line, or null when it is on a category.</param>
/// <param name="CategoryId">The category, or null when it is on a line.</param>
/// <param name="Amount">How much of the payment goes there.</param>
public sealed record StatementRowTarget(LineId? LineId, CategoryId? CategoryId, Money Amount);
