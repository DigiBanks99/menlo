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
/// Error indicating a rental unit name that another rental unit of the household already has, ignoring case.
/// </summary>
/// <param name="name">The name given.</param>
public sealed class RentalUnitNameTakenError(string name)
    : BudgetError("RentalUnit.NameTaken", $"There is already a rental unit called \"{name}\".")
{
    /// <summary>
    /// Gets the name given.
    /// </summary>
    public string Name { get; } = name;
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

/// <summary>
/// Error indicating a rental share on an income line. Only an expense line can be shared with a rental unit.
/// </summary>
/// <param name="lineId">The line given.</param>
public sealed class RentalShareNotExpenseError(LineId lineId)
    : BudgetError("Budget.RentalShareNotExpense", "Only an expense line can have a rental share.")
{
    /// <summary>
    /// Gets the line given.
    /// </summary>
    public LineId LineId { get; } = lineId;
}

/// <summary>
/// Error indicating a rental share from a month before the current month. A frozen month never changes.
/// </summary>
/// <param name="month">The month given.</param>
public sealed class RentalShareMonthFrozenError(int month)
    : BudgetError("Budget.RentalShareMonthFrozen", "A rental share can only start in the current month or a later one.")
{
    /// <summary>
    /// Gets the month given.
    /// </summary>
    public int Month { get; } = month;
}

/// <summary>
/// Error indicating a rental share that isn't from 0 to 100 percent, or that would give a line's rental units more
/// than all of it in a month.
/// </summary>
/// <param name="reason">Why the share is refused.</param>
public sealed class InvalidRentalShareError(string reason)
    : BudgetError("Budget.InvalidRentalShare", reason);
