using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// What a member gives to add a line to a budget.
/// </summary>
/// <param name="CategoryId">The lowest-level category the line sits in.</param>
/// <param name="Name">The line's name.</param>
/// <param name="Direction">Whether the line is income or an expense.</param>
/// <param name="LineType">How the line's actuals are judged against its plan.</param>
/// <param name="Payers">The members who pay for it, with the share each pays. A payslip line without any is paid by the payslip's owner.</param>
/// <param name="Beneficiary">Who the line is for. A payslip line without one is for the payslip's owner.</param>
/// <param name="CanBeCut">Whether the agent may suggest cutting it.</param>
/// <param name="RentalUnitId">The rental unit an income line is utility recovery for, if it is one.</param>
/// <param name="TakesPayments">Whether payments can be recorded on it. On by default; off for a payslip line.</param>
/// <param name="PayslipId">The payslip the line is part of, when it is a payslip line.</param>
/// <param name="PayslipKind">What the line is on its payslip. Given with the payslip, and only then.</param>
/// <param name="IsTaxed">Whether a company contribution is taxed.</param>
public sealed record NewLine(
    CategoryId CategoryId,
    string? Name,
    LineDirection? Direction,
    LineType? LineType,
    IReadOnlyList<Payer> Payers,
    Beneficiary? Beneficiary,
    bool CanBeCut = false,
    RentalUnitId? RentalUnitId = null,
    bool TakesPayments = true,
    PayslipId? PayslipId = null,
    PayslipKind? PayslipKind = null,
    bool IsTaxed = true);
