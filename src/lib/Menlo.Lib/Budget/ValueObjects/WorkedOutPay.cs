using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// How a payslip's pay is worked out: from its package (<see cref="PackagePay"/>) or from an hourly rate
/// (<see cref="HourlyPay"/>). A payslip has one of the two, or none when its lines are typed.
/// </summary>
public abstract class WorkedOutPay
{
    private protected WorkedOutPay()
    {
    }

    /// <summary>
    /// Gets the lines it works out.
    /// </summary>
    public abstract IReadOnlyList<LineId> LineIds { get; }

    /// <summary>
    /// Gets the month of the first typed package or rate: 1 to 12, or 0 for December of the year before. Months before it
    /// aren't worked out.
    /// </summary>
    public abstract int FirstMonth { get; }

    /// <summary>
    /// Whether it works out what a line plans in a month.
    /// </summary>
    /// <param name="lineId">The line.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    public bool WorksOut(LineId lineId, int month) => LineIds.Contains(lineId) && month >= FirstMonth;

    /// <summary>
    /// What one of its lines plans in a month.
    /// </summary>
    /// <param name="lineId">The line, one of <see cref="LineIds"/>.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    /// <param name="amountOf">What another of its lines plans in the month, a month typed over included.</param>
    /// <returns>The amount, or <see langword="null"/> for a month before <see cref="FirstMonth"/>.</returns>
    public abstract Money? AmountFor(LineId lineId, int month, Func<LineId, int, Money> amountOf);

    /// <summary>
    /// Why a line it works out can't be changed by hand.
    /// </summary>
    internal abstract LineFollowsPayError Refusal(LineId lineId);

    /// <summary>
    /// Why a line it works out can't be removed.
    /// </summary>
    internal abstract LineInUseError RemovalRefusal(LineId lineId, string name);
}
