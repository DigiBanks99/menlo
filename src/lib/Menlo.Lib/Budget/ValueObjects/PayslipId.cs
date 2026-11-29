namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// Represents a strongly-typed identifier for a payslip.
/// </summary>
/// <param name="Value">The underlying unique identifier.</param>
public readonly record struct PayslipId(Guid Value)
{
    /// <summary>
    /// Creates a new PayslipId with a new unique value.
    /// </summary>
    public static PayslipId NewId() => new(Guid.NewGuid());

    /// <summary>
    /// Returns the string representation of the payslip ID.
    /// </summary>
    public override string ToString() => Value.ToString();
}
