namespace Menlo.Api.Budget;

/// <summary>
/// A payslip's page: how its pay and its tax are worked out, and its pay in each month.
/// </summary>
/// <param name="Payslip">The payslip.</param>
/// <param name="TaxLines">Its tax lines, by name.</param>
/// <param name="KnownTaxLineId">The tax line worked out from the known taxes, or <see langword="null"/> while there are none.</param>
/// <param name="KnownTaxes">Its known taxes, earliest month first.</param>
/// <param name="Months">Its pay in each of the twelve months, January first.</param>
/// <param name="FirstOpenMonth">The first month that can still change, or <see langword="null"/> when the whole year has passed.</param>
/// <param name="Earnings">Its earnings that can be the cash of a package or the pay of an hourly rate, by name.</param>
/// <param name="Contributions">Its company contributions that can be a fund of a package, by name.</param>
/// <param name="Package">Its package, or <see langword="null"/> when it has none.</param>
/// <param name="Hourly">Its hourly rate and hours, or <see langword="null"/> when it has none.</param>
public sealed record PayslipPayDto(
    PayslipDto Payslip,
    IReadOnlyList<LineDto> TaxLines,
    Guid? KnownTaxLineId,
    IReadOnlyList<KnownTaxDto> KnownTaxes,
    IReadOnlyList<PayslipMonthDto> Months,
    int? FirstOpenMonth,
    IReadOnlyList<LineDto> Earnings,
    IReadOnlyList<LineDto> Contributions,
    PayslipPackageDto? Package,
    PayslipHourlyDto? Hourly);

/// <summary>
/// The tax of a real payslip.
/// </summary>
/// <param name="Month">The month it is from: 1 to 12, or 0 for December of the year before.</param>
/// <param name="Tax">The tax on it, in rand.</param>
/// <param name="TaxableIncome">The taxable income on it, in rand.</param>
/// <param name="TopRate">The top rate, from 0 to 100 with up to four decimals.</param>
public sealed record KnownTaxDto(int Month, decimal Tax, decimal TaxableIncome, decimal TopRate);

/// <summary>
/// A payslip's pay in a month, as it is planned.
/// </summary>
/// <param name="Month">The month, from 1 to 12.</param>
/// <param name="TaxableIncome">The taxable income, in rand.</param>
/// <param name="Tax">What its tax lines plan, in rand.</param>
/// <param name="NetPay">The net pay, in rand.</param>
public sealed record PayslipMonthDto(int Month, decimal TaxableIncome, decimal Tax, decimal NetPay);

/// <summary>
/// What a change on the payslip's page did to the net pay: the first month it changed, and the whole year.
/// </summary>
/// <param name="FromMonth">The month, from 1 to 12.</param>
/// <param name="NetPay">What the net pay plans in it now, in rand.</param>
/// <param name="Difference">How much more that is than before, in rand; negative for less.</param>
/// <param name="YearNetPay">What the net pay plans in the whole year now, in rand.</param>
/// <param name="YearDifference">How much more that is than before, in rand; negative for less.</param>
public sealed record NetPayChangeDto(int FromMonth, decimal NetPay, decimal Difference, decimal YearNetPay, decimal YearDifference);

/// <summary>
/// A known tax to add to a payslip.
/// </summary>
/// <param name="Month">The month it is from: 1 to 12, or 0 for December of the year before.</param>
/// <param name="Tax">The tax on it, in rand.</param>
/// <param name="TaxableIncome">The taxable income on it, in rand.</param>
/// <param name="TopRate">The top rate, from 0 to 100 with up to four decimals.</param>
/// <param name="LineId">The tax line it is for, needed when the payslip has several and no known tax yet.</param>
public sealed record SetKnownTaxRequest(int Month, decimal Tax, decimal TaxableIncome, decimal TopRate, Guid? LineId = null);
