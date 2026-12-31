namespace Menlo.Api.Budget;

/// <summary>
/// A payslip's hourly rate and hours, and the line worked out from them.
/// </summary>
/// <param name="Rates">The rates typed from real payslips, at least one, earliest month first.</param>
/// <param name="Line">The earning they work out.</param>
/// <param name="Hours">The hours that are paid in each of the twelve months, January first.</param>
public sealed record PayslipHourlyDto(IReadOnlyList<HourlyRateDto> Rates, PayLineDto Line, IReadOnlyList<decimal> Hours)
{
    /// <summary>The rate that counts for a month, or <see langword="null"/> before the first one.</summary>
    /// <param name="month">The month, from 1 to 12, or 0 for December of the year before.</param>
    public HourlyRateDto? For(int month) => Rates.LastOrDefault(rate => rate.Month <= month);
}

/// <summary>
/// The hourly rate of a real payslip.
/// </summary>
/// <param name="Month">The month it counts from: 1 to 12, or 0 for December of the year before.</param>
/// <param name="Amount">What an hour pays, in rand.</param>
public sealed record HourlyRateDto(int Month, decimal Amount);

/// <summary>
/// How a payslip's pay is worked out from an hourly rate.
/// </summary>
/// <param name="Line">The line for the pay.</param>
/// <param name="FirstRate">The first rate, needed when the payslip has none yet.</param>
/// <param name="Hours">The hours of every month, needed when the payslip has none yet.</param>
public sealed record SetUpHourlyRequest(PayLineRequest Line, HourlyRateDto? FirstRate = null, decimal? Hours = null);
