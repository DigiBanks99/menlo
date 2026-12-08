using CSharpFunctionalExtensions;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Errors;

namespace Menlo.Lib.Common.ValueObjects;

/// <summary>
/// Represents a monetary value with currency.
/// Immutable value object that ensures precision and currency safety.
/// </summary>
public readonly record struct Money : IComparable<Money>
{
    /// <summary>The total digits a stored amount can have: PostgreSQL's <c>numeric(18,2)</c>.</summary>
    public const int StoredPrecision = 18;

    /// <summary>The decimals a stored amount can have: rand and cents.</summary>
    public const int StoredScale = 2;

    /// <summary>The largest amount, and the most below zero, that can be stored: 9 999 999 999 999 999.99.</summary>
    public const decimal MaxStoredAmount = 9_999_999_999_999_999.99m;

    /// <summary>
    /// Gets the monetary amount with 2 decimal places precision.
    /// </summary>
    public decimal Amount { get; init; }

    /// <summary>
    /// Gets the currency code (e.g., "ZAR", "USD"). Always uppercase.
    /// </summary>
    public string Currency { get; init; }

    /// <summary>
    /// Initializes a new instance of the <see cref="Money"/> struct.
    /// This constructor is private and used only by EF Core for hydration.
    /// Use the <see cref="Create"/> factory method for all other construction.
    /// </summary>
    /// <param name="amount">The monetary amount.</param>
    /// <param name="currency">The currency code.</param>
    private Money(decimal amount, string currency)
    {
        // Adding 0.00 gives the amount the two decimals it has once stored, so 0 reads back as 0.00
        Amount = Math.Round(amount, 2, MidpointRounding.ToEven) + 0.00m;
        Currency = currency.ToUpperInvariant();
    }

    /// <summary>
    /// Creates a new Money instance with validation.
    /// </summary>
    /// <param name="amount">The monetary amount.</param>
    /// <param name="currency">The currency code.</param>
    /// <returns>Success with Money if valid; Failure with EmptyCurrencyError if currency is empty.</returns>
    public static Result<Money, Error> Create(decimal amount, string currency)
    {
        return string.IsNullOrWhiteSpace(currency) ? (Result<Money, Error>)new EmptyCurrencyError() : (Result<Money, Error>)new Money(amount, currency);
    }

    /// <summary>
    /// Gets whether an amount can be stored as it is: in rand and cents, with no more than <see cref="MaxStoredAmount"/>
    /// either side of zero.
    /// </summary>
    /// <param name="amount">The amount to check.</param>
    /// <returns><see langword="true"/> when storing the amount changes nothing about it.</returns>
    public static bool IsStorable(decimal amount) =>
        amount >= -MaxStoredAmount && amount <= MaxStoredAmount && decimal.Round(amount, StoredScale) == amount;

    /// <summary>
    /// Gets whether this amount is within <see cref="MaxStoredAmount"/> either side of zero.
    /// </summary>
    public bool IsWithinStoredRange => Amount >= -MaxStoredAmount && Amount <= MaxStoredAmount;

    /// <summary>
    /// Creates a Money instance from an amount that is refused rather than rounded: one with more than two decimals,
    /// or beyond <see cref="MaxStoredAmount"/>, can't be stored as it was given.
    /// </summary>
    /// <param name="amount">The monetary amount.</param>
    /// <param name="currency">The currency code.</param>
    /// <returns>Success with Money; Failure with InvalidMoneyAmountError or EmptyCurrencyError.</returns>
    public static Result<Money, Error> CreateStorable(decimal amount, string currency) =>
        IsStorable(amount) ? Create(amount, currency) : new InvalidMoneyAmountError();

    /// <summary>
    /// Creates a Money instance with zero amount in the specified currency.
    /// </summary>
    /// <param name="currency">The currency code.</param>
    /// <returns>Money with zero amount.</returns>
    public static Money Zero(string currency) => new(0, currency);

    /// <summary>
    /// Adds two Money values.
    /// </summary>
    /// <param name="other">The Money value to add.</param>
    /// <returns>Success with the sum if currencies match; Failure with CurrencyMismatchError otherwise.</returns>
    public Result<Money, Error> Add(Money other)
    {
        return !Currency.Equals(other.Currency, StringComparison.Ordinal)
            ? (Result<Money, Error>)new CurrencyMismatchError(Currency, other.Currency)
            : (Result<Money, Error>)new Money(Amount + other.Amount, Currency);
    }

    /// <summary>
    /// Subtracts one Money value from another.
    /// </summary>
    /// <param name="other">The Money value to subtract.</param>
    /// <returns>Success with the difference if currencies match; Failure with CurrencyMismatchError otherwise.</returns>
    public Result<Money, Error> Subtract(Money other)
    {
        return !Currency.Equals(other.Currency, StringComparison.Ordinal)
            ? (Result<Money, Error>)new CurrencyMismatchError(Currency, other.Currency)
            : (Result<Money, Error>)new Money(Amount - other.Amount, Currency);
    }

    /// <summary>
    /// Multiplies Money by a factor.
    /// </summary>
    /// <param name="factor">The factor to multiply by.</param>
    /// <returns>New Money with the multiplied amount.</returns>
    public Money Multiply(decimal factor)
    {
        return new Money(Amount * factor, Currency);
    }

    /// <summary>
    /// Divides Money by a divisor.
    /// </summary>
    /// <param name="divisor">The divisor.</param>
    /// <returns>Success with the divided Money; Failure with DivisionByZeroError if divisor is zero.</returns>
    public Result<Money, Error> Divide(decimal divisor)
    {
        return divisor == 0 ? (Result<Money, Error>)new DivisionByZeroError() : (Result<Money, Error>)new Money(Amount / divisor, Currency);
    }

    /// <summary>
    /// Allocates Money into equal parts using the Penny Allocation pattern.
    /// Distributes any remainder cents to the first parts to ensure the sum equals the original amount.
    /// </summary>
    /// <param name="parts">The number of parts to allocate into. Must be greater than zero.</param>
    /// <returns>Success with list of Money parts; Failure with InvalidAllocationError if parts is invalid.</returns>
    public Result<IReadOnlyList<Money>, Error> Allocate(int parts)
    {
        if (parts <= 0)
        {
            return new InvalidAllocationError("Number of parts must be greater than zero");
        }

        // Convert to cents to avoid decimal precision issues
        long amountInCents = (long)(Amount * 100);
        long baseAllocation = amountInCents / parts;
        long remainder = amountInCents % parts;

        // The remainder has the same sign as the amount (truncating division), so each
        // leftover cent moves the part away from zero in the amount's direction.
        long centStep = remainder < 0 ? -1 : 1;
        long remainderCents = Math.Abs(remainder);

        List<Money> result = new(parts);

        for (int i = 0; i < parts; i++)
        {
            // Distribute remainder cents to first parts
            long allocation = baseAllocation + (i < remainderCents ? centStep : 0);
            result.Add(new Money(allocation / 100m, Currency));
        }

        return result;
    }

    /// <summary>
    /// Allocates Money according to specified ratios using the Penny Allocation pattern.
    /// </summary>
    /// <param name="ratios">The ratios for allocation. All must be non-negative, at least one must be positive.</param>
    /// <returns>Success with list of Money parts; Failure with InvalidAllocationError if ratios are invalid.</returns>
    public Result<IReadOnlyList<Money>, Error> Allocate(params int[] ratios)
    {
        if (ratios == null || ratios.Length == 0)
        {
            return new InvalidAllocationError("At least one ratio must be provided");
        }

        if (ratios.Any(r => r < 0))
        {
            return new InvalidAllocationError("Ratios cannot be negative");
        }

        int totalRatio = ratios.Sum();
        if (totalRatio == 0)
        {
            return new InvalidAllocationError("At least one ratio must be greater than zero");
        }

        // Convert to cents
        long amountInCents = (long)(Amount * 100);
        List<Money> result = new(ratios.Length);
        long allocated = 0;

        for (int i = 0; i < ratios.Length; i++)
        {
            long share;

            if (i == ratios.Length - 1)
            {
                // Last allocation gets any remainder to ensure sum equals original
                share = amountInCents - allocated;
            }
            else
            {
                share = (amountInCents * ratios[i]) / totalRatio;
                allocated += share;
            }

            result.Add(new Money(share / 100m, Currency));
        }

        return result;
    }

    /// <summary>
    /// Compares this Money instance to another.
    /// Throws ArgumentException if currencies don't match (required for operator overloads).
    /// </summary>
    /// <param name="other">The Money to compare to.</param>
    /// <returns>
    /// A value less than 0 if this is less than other;
    /// 0 if this equals other;
    /// A value greater than 0 if this is greater than other.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when currencies don't match.</exception>
    public int CompareTo(Money other)
    {
        return !Currency.Equals(other.Currency, StringComparison.Ordinal)
            ? throw new ArgumentException(
                $"Cannot compare Money with different currencies: '{Currency}' vs '{other.Currency}'",
                nameof(other))
            : Amount.CompareTo(other.Amount);
    }

    public static bool operator <(Money left, Money right) => left.CompareTo(right) < 0;
    public static bool operator <=(Money left, Money right) => left.CompareTo(right) <= 0;
    public static bool operator >(Money left, Money right) => left.CompareTo(right) > 0;
    public static bool operator >=(Money left, Money right) => left.CompareTo(right) >= 0;
}


