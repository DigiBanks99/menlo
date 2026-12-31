using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// How a payslip's pay comes from its total package: the funds come out of it, and the cash is what is left.
/// </summary>
public sealed class PackagePay : WorkedOutPay
{
    internal PackagePay(LineId cashLineId, IEnumerable<Fund> funds, IEnumerable<TypedPackage> typedPackages)
    {
        CashLineId = cashLineId;
        Funds = [.. funds.OrderBy(fund => fund.Position)];
        TypedPackages = [.. typedPackages.OrderBy(typed => typed.Month)];
        LineIds = [.. Funds.Select(fund => fund.LineId), cashLineId];
    }

    /// <summary>
    /// Gets the earning that plans what is left of the package.
    /// </summary>
    public LineId CashLineId { get; }

    /// <summary>
    /// Gets the funds, in the order they were typed.
    /// </summary>
    public IReadOnlyList<Fund> Funds { get; }

    /// <summary>
    /// Gets the packages typed from real payslips, at least one, the first month first.
    /// </summary>
    public IReadOnlyList<TypedPackage> TypedPackages { get; }

    /// <summary>
    /// The package that counts for a month: the latest typed one at or before it.
    /// </summary>
    /// <param name="month">The month, from 1 to 12, or <see cref="TypedPackage.DecemberBefore"/>.</param>
    /// <returns>The typed package, or <see langword="null"/> for a month before the first one.</returns>
    public TypedPackage? For(int month) => TypedPackages.LastOrDefault(typed => typed.Month <= month);

    /// <inheritdoc />
    public override IReadOnlyList<LineId> LineIds { get; }

    /// <inheritdoc />
    public override int FirstMonth => TypedPackages[0].Month;

    /// <inheritdoc />
    public override Money? AmountFor(LineId lineId, int month, Func<LineId, int, Money> amountOf) =>
        For(month) is not { } typed ? null
        : Funds.FirstOrDefault(fund => fund.LineId == lineId) is { } own ? PayslipCalculator.Fund(typed.Amount, own.Share)
        : PayslipCalculator.Cash(typed.Amount, Funds.Select(fund => amountOf(fund.LineId, month)));

    internal override LineFollowsPayError Refusal(LineId lineId) => new LineFollowsPackageError(lineId);

    internal override LineInUseError RemovalRefusal(LineId lineId, string name) =>
        new(lineId, $"The payslip's package works out {name}, so it can't be removed. Take it out of the package on the payslip's page first.");
}
