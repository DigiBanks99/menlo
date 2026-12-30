using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// How a payslip's pay comes from its total package: the funds come out of it, and the cash is what is left.
/// </summary>
public sealed class PackagePay
{
    internal PackagePay(LineId cashLineId, IEnumerable<Fund> funds, IEnumerable<TypedPackage> typedPackages)
    {
        CashLineId = cashLineId;
        Funds = [.. funds.OrderBy(fund => fund.Position)];
        TypedPackages = [.. typedPackages.OrderBy(typed => typed.Month)];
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

    /// <summary>
    /// Whether a line is the cash or one of the funds.
    /// </summary>
    /// <param name="lineId">The line.</param>
    public bool Uses(LineId lineId) => lineId == CashLineId || Funds.Any(fund => fund.LineId == lineId);

    /// <summary>
    /// Whether the package works out what a line plans in a month: the cash and the funds, from the first typed package.
    /// </summary>
    /// <param name="lineId">The line.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    public bool WorksOut(LineId lineId, int month) => Uses(lineId) && For(month) is not null;

    /// <summary>
    /// What the cash or a fund plans in a month.
    /// </summary>
    /// <param name="lineId">The cash line, or a fund's.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    /// <param name="amountOf">What a fund plans in the month, a month typed over included.</param>
    /// <returns>The amount, or <see langword="null"/> for a month before the first typed package.</returns>
    public Money? AmountFor(LineId lineId, int month, Func<LineId, int, Money> amountOf) =>
        For(month) is not { } typed ? null
        : Funds.FirstOrDefault(fund => fund.LineId == lineId) is { } own ? PayslipCalculator.Fund(typed.Amount, own.Share)
        : PayslipCalculator.Cash(typed.Amount, Funds.Select(fund => amountOf(fund.LineId, month)));
}
