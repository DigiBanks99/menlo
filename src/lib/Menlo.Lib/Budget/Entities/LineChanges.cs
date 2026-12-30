using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// What a member changes about a line. A value left out (<see langword="null"/>) leaves that part as it is. A line's
/// direction is never changed.
/// </summary>
/// <param name="CategoryId">The lowest-level category to move the line to.</param>
/// <param name="Name">The line's new name.</param>
/// <param name="LineType">The line's new type.</param>
/// <param name="Payers">The line's new payers, replacing the old ones.</param>
/// <param name="Beneficiary">Who the line is now for.</param>
/// <param name="CanBeCut">Whether the agent may suggest cutting the line.</param>
/// <param name="PayslipId">The payslip to make the line part of. Given with <paramref name="PayslipKind"/>, and only
/// then.</param>
/// <param name="PayslipKind">What the line is on that payslip.</param>
/// <param name="Percentage">Sets or clears the line's percentage (see <see cref="PercentageChange"/>); left out, it stays.</param>
/// <param name="IsTaxed">Whether a company contribution is taxed.</param>
public sealed record LineChanges(
    CategoryId? CategoryId = null,
    string? Name = null,
    LineType? LineType = null,
    IReadOnlyList<Payer>? Payers = null,
    Beneficiary? Beneficiary = null,
    bool? CanBeCut = null,
    PayslipId? PayslipId = null,
    PayslipKind? PayslipKind = null,
    PercentageChange? Percentage = null,
    bool? IsTaxed = null);

/// <summary>
/// A change to a line's percentage.
/// </summary>
/// <param name="Value">The new percentage, or <see langword="null"/> to clear it.</param>
public readonly record struct PercentageChange(Percentage? Value);
