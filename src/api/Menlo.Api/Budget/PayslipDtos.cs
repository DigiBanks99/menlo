namespace Menlo.Api.Budget;

/// <summary>
/// The body of <c>POST /api/budgets/{year}/payslips</c>: the new payslip.
/// </summary>
/// <param name="OwnerId">The ID of the member the payslip belongs to, from <c>GET /api/members</c>.</param>
/// <param name="Name">The payslip's name, such as "Main job".</param>
/// <param name="CategoryId">The ID of the lowest-level category its net pay sits in. When left out, the net pay goes
/// with the other payslips' net pay or, for the budget's first payslip, in a top-level category called "Payslips",
/// which is made if the budget has none.</param>
public sealed record CreatePayslipRequest(Guid OwnerId, string? Name, Guid? CategoryId = null);

/// <summary>
/// The body of <c>PATCH /api/budgets/{year}/payslips/{payslipId}</c>: what to change.
/// </summary>
/// <param name="Name">The payslip's new name, or <see langword="null"/> to keep the name it has.</param>
public sealed record UpdatePayslipRequest(string? Name);

/// <summary>
/// A member's payslip.
/// </summary>
/// <param name="Id">The payslip's ID.</param>
/// <param name="OwnerId">The ID of the member it belongs to.</param>
/// <param name="Name">Its name.</param>
/// <param name="NetPay">Its net pay, a line made with the payslip.</param>
/// <param name="NetPayPlan">What the net pay plans in each month it has been planned for: earnings less deductions
/// before tax, tax and deductions after tax, from the payslip's lines.</param>
/// <param name="TaxableIncome">Its taxable income in each month of the year, in rand: earnings plus the company
/// contributions that are taxed, less deductions before tax. Worked out on each read from what the lines plan.</param>
public sealed record PayslipDto(
    Guid Id,
    Guid OwnerId,
    string Name,
    LineDto NetPay,
    IReadOnlyList<PlannedMonthDto> NetPayPlan,
    IReadOnlyList<PlannedMonthDto> TaxableIncome);

/// <summary>
/// A payslip with the lines that are part of it.
/// </summary>
/// <param name="Payslip">The payslip.</param>
/// <param name="Lines">Its lines, each with the <c>PayslipKind</c> it has on the payslip. The net pay line is not one of them.</param>
public sealed record PayslipLinesDto(PayslipDto Payslip, IReadOnlyList<LineDto> Lines);
