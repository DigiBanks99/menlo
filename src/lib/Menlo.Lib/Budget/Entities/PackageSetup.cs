using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// What a member gives to have a payslip's pay worked out from its package, or to change its cash line and funds.
/// </summary>
/// <param name="Cash">The line for the cash.</param>
/// <param name="Funds">The funds, in the order they are shown.</param>
/// <param name="FirstPackage">The first package. It is only looked at when the payslip has none yet.</param>
public sealed record PackageSetup(PayLineChoice Cash, IReadOnlyList<FundSetup> Funds, TypedPackage? FirstPackage);

/// <summary>
/// A fund of the package.
/// </summary>
/// <param name="Line">Its line.</param>
/// <param name="Share">What it takes from the package.</param>
public sealed record FundSetup(PayLineChoice Line, FundShare Share);
