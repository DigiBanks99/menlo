using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// Where a line that a payslip's pay is worked out on comes from.
/// </summary>
public union PayLineChoice(NewPayLine, ExistingPayLine);

/// <summary>
/// A line that is made for the pay.
/// </summary>
/// <param name="Name">Its name.</param>
/// <param name="IsTaxed">Whether a fund is taxed. An earning always is.</param>
public sealed record NewPayLine(string? Name, bool IsTaxed = true);

/// <summary>
/// A line the payslip already has: an earning for the cash or the hourly pay, a company contribution for a fund.
/// </summary>
/// <param name="LineId">The line.</param>
public sealed record ExistingPayLine(LineId LineId);
