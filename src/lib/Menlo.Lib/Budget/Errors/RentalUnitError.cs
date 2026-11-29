using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Budget.Errors;

/// <summary>
/// Error indicating a name that can't be a rental unit's name: it is blank, or longer than
/// <see cref="RentalUnit.MaxNameLength"/> characters.
/// </summary>
/// <param name="name">The name given.</param>
public sealed class InvalidRentalUnitNameError(string? name)
    : BudgetError(
        "RentalUnit.InvalidName",
        $"A rental unit needs a name of 1 to {RentalUnit.MaxNameLength} characters.")
{
    /// <summary>
    /// Gets the name given.
    /// </summary>
    public string? Name { get; } = name;
}

/// <summary>
/// Error indicating there is no rental unit with the ID given.
/// </summary>
/// <param name="rentalUnitId">The ID given.</param>
public sealed class RentalUnitNotFoundError(RentalUnitId rentalUnitId)
    : BudgetError("RentalUnit.NotFound", "There is no such rental unit.")
{
    /// <summary>
    /// Gets the ID given.
    /// </summary>
    public RentalUnitId RentalUnitId { get; } = rentalUnitId;
}

/// <summary>
/// Error indicating an expense line was tied to a rental unit. Only an income line can be utility recovery.
/// </summary>
/// <param name="rentalUnitId">The rental unit given.</param>
public sealed class UtilityRecoveryNotIncomeError(RentalUnitId rentalUnitId)
    : BudgetError("Budget.UtilityRecoveryNotIncome", "Only an income line can be utility recovery for a rental unit.")
{
    /// <summary>
    /// Gets the rental unit given.
    /// </summary>
    public RentalUnitId RentalUnitId { get; } = rentalUnitId;
}
