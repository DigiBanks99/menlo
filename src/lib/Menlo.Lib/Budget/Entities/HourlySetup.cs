using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// What a member gives to have a payslip's pay worked out from an hourly rate, or to change its line.
/// </summary>
/// <param name="Line">The line for the pay.</param>
/// <param name="FirstRate">The first rate. It is only looked at when the payslip has none yet.</param>
/// <param name="Hours">The hours of every month. They are only looked at when the payslip has none yet.</param>
public sealed record HourlySetup(PayLineChoice Line, HourlyRate? FirstRate, decimal? Hours);
