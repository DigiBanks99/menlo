using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// A company contribution that comes out of a payslip's package, such as a provident fund or a funeral policy. It takes a
/// percentage of each month's package, or a fixed amount.
/// </summary>
public sealed class Fund
{
    /// <summary>
    /// For EF Core.
    /// </summary>
    private Fund(LineId lineId) => LineId = lineId;

    internal Fund(LineId lineId, FundShare share, int position)
        : this(lineId) => Change(share, position);

    /// <summary>
    /// Gets the company contribution line that plans it.
    /// </summary>
    public LineId LineId { get; }

    /// <summary>
    /// Gets the percentage of the package, from 0 to 100 with up to four decimals, or <see langword="null"/> when it is a
    /// fixed amount.
    /// </summary>
    public decimal? Percentage { get; private set; }

    /// <summary>
    /// Gets the fixed amount, or <see langword="null"/> when it is a percentage.
    /// </summary>
    public Money? Amount { get; private set; }

    /// <summary>
    /// Gets where it stands in the list the member typed.
    /// </summary>
    public int Position { get; private set; }

    /// <summary>
    /// Gets what it takes from the package.
    /// </summary>
    public FundShare Share => Percentage is { } percentage ? new PercentOfPackage(percentage) : new FixedFundAmount(Amount!.Value);

    internal void Change(FundShare share, int position)
    {
        (Percentage, Amount) = share switch
        {
            PercentOfPackage percent => ((decimal?)percent.Percent, (Money?)null),
            FixedFundAmount amount => (null, amount.Amount)
        };
        Position = position;
    }
}

/// <summary>
/// What a fund takes from a month's package.
/// </summary>
public union FundShare(PercentOfPackage, FixedFundAmount);

/// <summary>
/// A percentage of the package.
/// </summary>
/// <param name="Percent">The percentage, from 0 to 100 with up to four decimals.</param>
public sealed record PercentOfPackage(decimal Percent);

/// <summary>
/// The same amount each month.
/// </summary>
/// <param name="Amount">The amount, R0 or more.</param>
public sealed record FixedFundAmount(Money Amount);
