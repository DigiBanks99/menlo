namespace Menlo.Api.Budget;

/// <summary>
/// A payslip's package, and the lines worked out from it.
/// </summary>
/// <param name="TypedPackages">The packages typed from real payslips, at least one, earliest month first.</param>
/// <param name="Cash">The earning that is left of the package.</param>
/// <param name="Funds">The funds that come out of it, in the member's order.</param>
public sealed record PayslipPackageDto(
    IReadOnlyList<TypedPackageDto> TypedPackages,
    PackageLineDto Cash,
    IReadOnlyList<PayslipFundDto> Funds)
{
    /// <summary>The package that counts for a month, or <see langword="null"/> before the first one.</summary>
    /// <param name="month">The month, from 1 to 12, or 0 for December of the year before.</param>
    public TypedPackageDto? For(int month) => TypedPackages.LastOrDefault(typed => typed.Month <= month);
}

/// <summary>
/// The package of a real payslip.
/// </summary>
/// <param name="Month">The month it counts from: 1 to 12, or 0 for December of the year before.</param>
/// <param name="Amount">The package, in rand.</param>
public sealed record TypedPackageDto(int Month, decimal Amount);

/// <summary>
/// A line that is worked out from a package.
/// </summary>
/// <param name="LineId">The line's ID.</param>
/// <param name="Name">Its name.</param>
/// <param name="IsTaxed">Whether it is taxed.</param>
/// <param name="Months">What it plans in each of the twelve months, January first, in rand.</param>
public sealed record PackageLineDto(Guid LineId, string Name, bool IsTaxed, IReadOnlyList<decimal> Months);

/// <summary>
/// A fund that comes out of a package: a percentage of it or a fixed amount.
/// </summary>
/// <param name="Line">Its line.</param>
/// <param name="Percentage">The percentage of the package, or <see langword="null"/> when it is fixed.</param>
/// <param name="Amount">The fixed amount in rand, or <see langword="null"/> when it is a percentage.</param>
public sealed record PayslipFundDto(PackageLineDto Line, decimal? Percentage, decimal? Amount);

/// <summary>
/// How a payslip's pay is worked out from its package.
/// </summary>
/// <param name="Cash">The line for the cash.</param>
/// <param name="Funds">The funds, in order.</param>
/// <param name="FirstPackage">The first package, needed when the payslip has none yet.</param>
public sealed record SetUpPackageRequest(PackageLineRequest Cash, IReadOnlyList<FundRequest> Funds, TypedPackageDto? FirstPackage = null);

/// <summary>
/// A line for the package: one the payslip has, or a new one.
/// </summary>
/// <param name="LineId">The line, or <see langword="null"/> for a new one.</param>
/// <param name="Name">The name of a new one.</param>
/// <param name="IsTaxed">Whether a new one is taxed.</param>
public sealed record PackageLineRequest(Guid? LineId, string? Name = null, bool IsTaxed = true);

/// <summary>
/// A fund for the package. It has a percentage or an amount.
/// </summary>
/// <param name="Line">Its line.</param>
/// <param name="Percentage">The percentage of the package.</param>
/// <param name="Amount">The fixed amount, in rand.</param>
public sealed record FundRequest(PackageLineRequest Line, decimal? Percentage, decimal? Amount);
