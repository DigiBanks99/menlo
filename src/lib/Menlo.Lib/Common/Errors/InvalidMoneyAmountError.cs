using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Common.Errors;

/// <summary>
/// Error raised when an amount has more than two decimals or is beyond <see cref="Money.MaxStoredAmount"/>, so it
/// can't be stored as it was given.
/// </summary>
public sealed class InvalidMoneyAmountError()
    : Error("MONEY_003", "An amount is in rand and cents, and no more than R9 999 999 999 999 999.99.");
