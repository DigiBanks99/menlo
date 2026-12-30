using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// How year copy raised an amount of a line that follows inflation: the percentage, and the amount it was raised from. It
/// is kept beside the raised amount, so the rise can be worked out again from where it started. An amount someone types
/// has none.
/// </summary>
public sealed class InflationRise
{
    private const int Cents = 2;

    /// <summary>
    /// Private constructor for EF Core hydration.
    /// </summary>
    private InflationRise(decimal? percent, Money from)
    {
        Percent = percent;
        From = from;
    }

    /// <summary>
    /// Gets the percentage the amount was raised by, such as 5 for 5%, or <see langword="null"/> when there was no
    /// inflation figure and the amount was copied as it was.
    /// </summary>
    public decimal? Percent { get; }

    /// <summary>
    /// Gets the amount before the rise.
    /// </summary>
    public Money From { get; }

    /// <summary>
    /// Gets the amount after the rise, to the cent and never below R0.
    /// </summary>
    public Money Raised => ToTheCent(Math.Max(0m, From.Amount * (1 + ((Percent ?? 0m) / 100m))), From.Currency);

    /// <summary>
    /// Makes the rise of an amount.
    /// </summary>
    /// <param name="from">The amount before the rise. It is rounded to the cent first, as it is stored.</param>
    /// <param name="percent">The inflation, or <see langword="null"/> when there is no figure.</param>
    internal static InflationRise Of(Money from, decimal? percent) => new(percent, ToTheCent(from));

    /// <summary>
    /// Rounds an amount to the cent, as it is stored.
    /// </summary>
    internal static Money ToTheCent(Money amount) => ToTheCent(amount.Amount, amount.Currency);

    private static Money ToTheCent(decimal amount, string currency) =>
        Money.Create(Math.Round(amount, Cents, MidpointRounding.AwayFromZero), currency).Value;
}
