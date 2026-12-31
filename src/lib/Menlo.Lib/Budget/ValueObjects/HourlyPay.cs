using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// How a payslip's pay comes from an hourly rate: the hours that are paid in a month, times the rate that counts for it.
/// </summary>
public sealed class HourlyPay : WorkedOutPay
{
    internal HourlyPay(LineId lineId, IEnumerable<HourlyRate> rates, IEnumerable<PaidHours> hours)
    {
        LineId = lineId;
        LineIds = [lineId];
        Rates = [.. rates.OrderBy(rate => rate.Month)];
        Hours = [.. hours.OrderBy(paid => paid.Month).Select(paid => paid.Hours)];
    }

    /// <summary>
    /// Gets the earning that plans the pay.
    /// </summary>
    public LineId LineId { get; }

    /// <summary>
    /// Gets the rates typed from real payslips, at least one, the first month first.
    /// </summary>
    public IReadOnlyList<HourlyRate> Rates { get; }

    /// <summary>
    /// Gets the hours that are paid in each of the twelve months, January first.
    /// </summary>
    public IReadOnlyList<decimal> Hours { get; }

    /// <summary>
    /// The rate that counts for a month: the latest typed one at or before it.
    /// </summary>
    /// <param name="month">The month, from 1 to 12, or <see cref="HourlyRate.DecemberBefore"/>.</param>
    /// <returns>The rate, or <see langword="null"/> for a month before the first one.</returns>
    public HourlyRate? For(int month) => Rates.LastOrDefault(rate => rate.Month <= month);

    /// <inheritdoc />
    public override IReadOnlyList<LineId> LineIds { get; }

    /// <inheritdoc />
    public override int FirstMonth => Rates[0].Month;

    /// <inheritdoc />
    public override Money? AmountFor(LineId lineId, int month, Func<LineId, int, Money> amountOf) =>
        For(month) is { } rate ? PayslipCalculator.HourlyPay(rate.Amount, Hours[month - 1]) : null;

    internal override LineFollowsPayError Refusal(LineId lineId) => new LineFollowsHourlyRateError(lineId);

    internal override LineInUseError RemovalRefusal(LineId lineId, string name) =>
        new(lineId, $"The payslip's hourly rate works out {name}, so it can't be removed. Choose another line for the pay on the payslip's page first.");
}
