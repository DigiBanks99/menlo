using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget;

/// <summary>
/// What the household recorded on the lines of its home loan in a year: the extra payments with their dates, and what was
/// paid on the interest and the capital together in each month. An unsorted payment isn't on a line, so it isn't here.
/// </summary>
public sealed class HomeLoanPayments
{
    private readonly Dictionary<int, decimal> _repaid = [];
    private readonly List<HomeLoanExtraPayment> _extra = [];

    private HomeLoanPayments()
    {
    }

    /// <summary>Gets nothing recorded.</summary>
    public static HomeLoanPayments None { get; } = new();

    /// <summary>
    /// Gets the extra payments, the first one first. One the bank paid back is below zero.
    /// </summary>
    public IReadOnlyList<HomeLoanExtraPayment> Extra => _extra;

    /// <summary>
    /// Reads what the payments of a budget come to for its home loan. A refund counts against what was paid.
    /// </summary>
    /// <param name="loan">The home loan.</param>
    /// <param name="payments">The payments of the loan's budget. Those on other lines don't matter.</param>
    public static HomeLoanPayments From(HomeLoan loan, IEnumerable<Payment> payments)
    {
        HomeLoanPayments recorded = new();
        foreach (Payment payment in payments.OrderBy(payment => payment.Date))
        {
            foreach (PaymentSplit split in payment.Splits)
            {
                if (split.LineId is not { } lineId)
                {
                    continue;
                }

                decimal amount = payment.Kind == PaymentKind.Refund ? -split.Amount.Amount : split.Amount.Amount;
                if (loan.WorksOut(lineId))
                {
                    recorded._repaid[payment.Date.Month] = recorded._repaid.GetValueOrDefault(payment.Date.Month) + amount;
                }
                else if (lineId == loan.ExtraPaymentsLineId && amount != 0m)
                {
                    recorded._extra.Add(new HomeLoanExtraPayment(payment.Date, Rand(amount)));
                }
            }
        }

        return recorded;
    }

    /// <summary>
    /// Gets what was paid on the interest and the capital together in a month.
    /// </summary>
    /// <param name="month">The month, from 1 to 12.</param>
    /// <returns>The amount, or <see langword="null"/> when nothing is recorded on them.</returns>
    public Money? RepaidIn(int month) => _repaid.TryGetValue(month, out decimal amount) ? Rand(amount) : null;

    /// <summary>
    /// Gets the extra payments of a month.
    /// </summary>
    /// <param name="month">The month, from 1 to 12.</param>
    public IReadOnlyList<HomeLoanExtraPayment> ExtraIn(int month) => [.. _extra.Where(payment => payment.On.Month == month)];

    private static Money Rand(decimal amount) => Money.Create(amount, PlanCalculator.Currency).Value;
}
