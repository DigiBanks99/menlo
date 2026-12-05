namespace Menlo.Api.Budget;

/// <summary>
/// A line in a view, with its figures in each month.
/// </summary>
/// <param name="LineId">The line's ID.</param>
/// <param name="Name">The line's name.</param>
/// <param name="CategoryId">The lowest-level category the line is in.</param>
/// <param name="Direction">Whether the line is income or an expense.</param>
/// <param name="Planned">What the view's share of the line plans in each month, January first, in rand.</param>
/// <param name="Actual">The view's share of the line's actual in each month: what the members made or received, or the
/// plan standing in shared by who pays; <see langword="null"/> where an unsorted split turns the stand-in off.</param>
public sealed record ViewLineDto(
    Guid LineId,
    string Name,
    Guid CategoryId,
    string Direction,
    IReadOnlyList<decimal> Planned,
    IReadOnlyList<decimal?> Actual);

/// <summary>
/// A payslip line in a view.
/// </summary>
/// <param name="Line">The line's figures. Its plan stands in as its actual, except net pay.</param>
/// <param name="Kind">Its payslip kind, or <see langword="null"/> for net pay.</param>
/// <param name="IsNetPay">Whether this is the payslip's net pay line.</param>
public sealed record ViewPayslipLineDto(ViewLineDto Line, string? Kind, bool IsNetPay);

/// <summary>
/// A payslip in a view, with its taxable income and net pay.
/// </summary>
/// <param name="Id">The payslip's ID.</param>
/// <param name="OwnerId">The member it belongs to.</param>
/// <param name="Name">Its name.</param>
/// <param name="Lines">Its lines, net pay among them.</param>
/// <param name="TaxableIncome">Its taxable income in each month, January first, in rand.</param>
/// <param name="NetPay">What its net pay plans in each month, January first, in rand.</param>
public sealed record ViewPayslipDto(
    Guid Id,
    Guid OwnerId,
    string Name,
    IReadOnlyList<ViewPayslipLineDto> Lines,
    IReadOnlyList<decimal> TaxableIncome,
    IReadOnlyList<decimal> NetPay);

/// <summary>
/// A view's totals in each month, January first, in rand. Income is net pay and other income, never a payslip's gross.
/// </summary>
/// <param name="IncomePlanned">The income planned.</param>
/// <param name="IncomeActual">The income's actual.</param>
/// <param name="ExpensesPlanned">The expenses planned.</param>
/// <param name="ExpensesActual">The expenses' actual, unsorted payments counted.</param>
/// <param name="NetPlanned">Income less expenses planned.</param>
/// <param name="NetActual">Income less expenses' actual.</param>
public sealed record ViewTotalsDto(
    IReadOnlyList<decimal> IncomePlanned,
    IReadOnlyList<decimal> IncomeActual,
    IReadOnlyList<decimal> ExpensesPlanned,
    IReadOnlyList<decimal> ExpensesActual,
    IReadOnlyList<decimal> NetPlanned,
    IReadOnlyList<decimal> NetActual);

/// <summary>
/// A member's net in the household view, for the view picker.
/// </summary>
/// <param name="MemberId">The member's ID.</param>
/// <param name="Name">The member's display name; "Member" for one the budget names who hasn't signed in.</param>
/// <param name="NetPlanned">The member's net planned in each month, January first, in rand.</param>
/// <param name="NetActual">The member's net actual in each month, January first, in rand.</param>
public sealed record MemberNetDto(Guid MemberId, string Name, IReadOnlyList<decimal> NetPlanned, IReadOnlyList<decimal> NetActual);

/// <summary>
/// A personal or household view of a budget year.
/// </summary>
/// <param name="Year">The calendar year.</param>
/// <param name="MemberId">The member whose view this is, or <see langword="null"/> for the household's.</param>
/// <param name="Payslips">The payslips in the view, with their taxable income and net pay.</param>
/// <param name="Lines">The other lines: income not on a payslip, then expenses.</param>
/// <param name="Totals">The view's totals and net in each month.</param>
/// <param name="Members">Each member's net, in the household view; <see langword="null"/> in a personal view.</param>
public sealed record BudgetViewDto(
    int Year,
    Guid? MemberId,
    IReadOnlyList<ViewPayslipDto> Payslips,
    IReadOnlyList<ViewLineDto> Lines,
    ViewTotalsDto Totals,
    IReadOnlyList<MemberNetDto>? Members);
