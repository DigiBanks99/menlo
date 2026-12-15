using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;

namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// The percentage a line plans of its base each month: a rate from 0 to 100 with up to four decimals, and the base it
/// follows.
/// </summary>
public sealed record Percentage
{
    private const int MaxDecimals = 4;
    private const decimal MaxRate = 100m;

    private Percentage(decimal rate, PercentageBase @base)
    {
        Rate = rate;
        Base = @base;
    }

    /// <summary>Gets the rate, from 0 to 100 with up to four decimals.</summary>
    public decimal Rate { get; }

    /// <summary>Gets what the line follows.</summary>
    public PercentageBase Base { get; }

    /// <summary>
    /// Makes a percentage.
    /// </summary>
    /// <param name="rate">The rate, from 0 to 100 with up to four decimals.</param>
    /// <param name="base">What the line follows.</param>
    /// <returns>The percentage, or why it can't be one: the rate is below 0, above 100 or has more than four decimals.</returns>
    public static Result<Percentage, BudgetError> Create(decimal rate, PercentageBase @base) =>
        IsValidRate(rate) ? new Percentage(rate, @base) : new InvalidPercentageError();

    /// <summary>
    /// Whether a rate is from 0 to 100 with up to four decimals.
    /// </summary>
    /// <param name="rate">The rate.</param>
    public static bool IsValidRate(decimal rate) => rate is >= 0m and <= MaxRate && decimal.Round(rate, MaxDecimals) == rate;

    /// <summary>
    /// Rebuilds a percentage that was stored, which was checked when it was made.
    /// </summary>
    internal static Percentage Restore(decimal rate, PercentageBase @base) => new(rate, @base);
}
