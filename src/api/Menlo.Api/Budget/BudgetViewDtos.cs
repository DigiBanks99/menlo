using Menlo.Lib.Budget;
using Menlo.Lib.Home;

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
/// <param name="StoredPlanned">While proposals are previewed, what the view's share of the line plans in the stored plan,
/// when the preview changes it; otherwise <see langword="null"/>.</param>
/// <param name="ProposalId">The proposal a new line is staged in, or <see langword="null"/> for a line of the plan.</param>
public sealed record ViewLineDto(
    Guid LineId,
    string Name,
    Guid CategoryId,
    string Direction,
    IReadOnlyList<decimal> Planned,
    IReadOnlyList<decimal?> Actual,
    IReadOnlyList<decimal>? StoredPlanned = null,
    Guid? ProposalId = null);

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
/// <param name="StoredNetPay">While proposals are previewed, what its net pay plans in the stored plan, when the preview
/// changes it; otherwise <see langword="null"/>.</param>
public sealed record ViewPayslipDto(
    Guid Id,
    Guid OwnerId,
    string Name,
    IReadOnlyList<ViewPayslipLineDto> Lines,
    IReadOnlyList<decimal> TaxableIncome,
    IReadOnlyList<decimal> NetPay,
    IReadOnlyList<decimal>? StoredNetPay = null);

/// <summary>
/// A view's totals in each month, January first, in rand. Income is net pay and other income, never a payslip's gross.
/// </summary>
/// <param name="IncomePlanned">The income planned.</param>
/// <param name="IncomeActual">The income's actual.</param>
/// <param name="ExpensesPlanned">The expenses planned.</param>
/// <param name="ExpensesActual">The expenses' actual, unsorted payments counted.</param>
/// <param name="NetPlanned">Income less expenses planned.</param>
/// <param name="NetActual">Income less expenses' actual.</param>
/// <param name="StoredIncomePlanned">While proposals are previewed, the income the stored plan has, when the preview
/// changes it; otherwise <see langword="null"/>.</param>
/// <param name="StoredExpensesPlanned">While proposals are previewed, the expenses the stored plan has, when the preview
/// changes them; otherwise <see langword="null"/>.</param>
/// <param name="StoredNetPlanned">While proposals are previewed, the net the stored plan has, when the preview changes
/// it; otherwise <see langword="null"/>.</param>
public sealed record ViewTotalsDto(
    IReadOnlyList<decimal> IncomePlanned,
    IReadOnlyList<decimal> IncomeActual,
    IReadOnlyList<decimal> ExpensesPlanned,
    IReadOnlyList<decimal> ExpensesActual,
    IReadOnlyList<decimal> NetPlanned,
    IReadOnlyList<decimal> NetActual,
    IReadOnlyList<decimal>? StoredIncomePlanned = null,
    IReadOnlyList<decimal>? StoredExpensesPlanned = null,
    IReadOnlyList<decimal>? StoredNetPlanned = null);

/// <summary>
/// A member's net in the household view, for the view picker.
/// </summary>
/// <param name="MemberId">The member's ID.</param>
/// <param name="Name">The member's display name; "Member" for one the budget names who hasn't signed in.</param>
/// <param name="NetPlanned">The member's net planned in each month, January first, in rand.</param>
/// <param name="NetActual">The member's net actual in each month, January first, in rand.</param>
/// <param name="StoredNetPlanned">While proposals are previewed, the net the stored plan has, when the preview changes
/// it; otherwise <see langword="null"/>.</param>
public sealed record MemberNetDto(
    Guid MemberId,
    string Name,
    IReadOnlyList<decimal> NetPlanned,
    IReadOnlyList<decimal> NetActual,
    IReadOnlyList<decimal>? StoredNetPlanned = null);

/// <summary>
/// What is unsorted on a category in a personal or household view.
/// </summary>
/// <param name="CategoryId">The lowest-level category the payments are on.</param>
/// <param name="Income">The unsorted income in each month, January first, in rand; <see langword="null"/> in a month
/// with none.</param>
/// <param name="Expenses">The unsorted expenses less refunds in each month, January first, in rand;
/// <see langword="null"/> in a month with none.</param>
public sealed record ViewUnsortedDto(Guid CategoryId, IReadOnlyList<decimal?> Income, IReadOnlyList<decimal?> Expenses);

/// <summary>
/// A personal or household view of a budget year.
/// </summary>
/// <param name="Year">The calendar year.</param>
/// <param name="MemberId">The member whose view this is, or <see langword="null"/> for the household's.</param>
/// <param name="Payslips">The payslips in the view, with their taxable income and net pay.</param>
/// <param name="Lines">The other lines: income not on a payslip, then expenses.</param>
/// <param name="Totals">The view's totals and net in each month.</param>
/// <param name="Members">Each member's net, in the household view; <see langword="null"/> in a personal view.</param>
/// <param name="Unsorted">What is unsorted on each category that has any, which the totals count.</param>
public sealed record BudgetViewDto(
    int Year,
    Guid? MemberId,
    IReadOnlyList<ViewPayslipDto> Payslips,
    IReadOnlyList<ViewLineDto> Lines,
    ViewTotalsDto Totals,
    IReadOnlyList<MemberNetDto>? Members,
    IReadOnlyList<ViewUnsortedDto> Unsorted);

/// <summary>
/// A line in a rental unit's view: the unit's part of it in each month, in rand, January first.
/// </summary>
/// <param name="LineId">The line's ID.</param>
/// <param name="Name">The line's name.</param>
/// <param name="CategoryId">The lowest-level category the line is in.</param>
/// <param name="Direction">"Income" for a utility recovery line, "Expense" for one the unit shares.</param>
/// <param name="Planned">What the unit's part of the line plans.</param>
/// <param name="Actual">The unit's part of the line's actual, or the plan standing in; <see langword="null"/> where an
/// unsorted split turns the stand-in off.</param>
/// <param name="StoredPlanned">While proposals are previewed, what the unit's part of the line plans in the stored plan,
/// when the preview changes it; otherwise <see langword="null"/>.</param>
/// <param name="ProposalId">The proposal a new line is staged in, or <see langword="null"/> for a line of the plan.</param>
public sealed record RentalViewLineDto(
    Guid LineId,
    string Name,
    Guid CategoryId,
    string Direction,
    IReadOnlyList<decimal> Planned,
    IReadOnlyList<decimal?> Actual,
    IReadOnlyList<decimal>? StoredPlanned = null,
    Guid? ProposalId = null);

/// <summary>
/// A rental unit's rental profit in one month, in rand.
/// </summary>
/// <param name="Month">The month, from 1 to 12.</param>
/// <param name="State">"Frozen" for a month that is over, "Current", or "Ahead".</param>
/// <param name="IncomePlanned">The utility recovery planned.</param>
/// <param name="IncomeActual">The utility recovery's actual.</param>
/// <param name="ExpensesPlanned">The unit's rental shares of expenses, planned.</param>
/// <param name="ExpensesActual">The unit's rental shares of expenses, actual.</param>
/// <param name="ProfitPlanned">The utility recovery less the rental shares, planned.</param>
/// <param name="ProfitActual">The utility recovery less the rental shares, actual.</param>
/// <param name="Variance">The actual profit less the planned profit.</param>
/// <param name="Band">The judgement: "NotKnown" until the month is over, then "OnPlan", "Better", "Worse" or
/// "WellWorse".</param>
/// <param name="StoredIncomePlanned">While proposals are previewed, the utility recovery the stored plan has, when the
/// preview changes it; otherwise <see langword="null"/>.</param>
/// <param name="StoredExpensesPlanned">While proposals are previewed, the rental shares the stored plan has, when the
/// preview changes them; otherwise <see langword="null"/>.</param>
/// <param name="StoredProfitPlanned">While proposals are previewed, the profit the stored plan has, when the preview
/// changes it; otherwise <see langword="null"/>.</param>
public sealed record RentalViewMonthDto(
    int Month,
    string State,
    decimal IncomePlanned,
    decimal IncomeActual,
    decimal ExpensesPlanned,
    decimal ExpensesActual,
    decimal ProfitPlanned,
    decimal ProfitActual,
    decimal Variance,
    string Band,
    decimal? StoredIncomePlanned = null,
    decimal? StoredExpensesPlanned = null,
    decimal? StoredProfitPlanned = null);

/// <summary>
/// A rental unit's view of a budget year.
/// </summary>
/// <param name="Year">The calendar year.</param>
/// <param name="RentalUnitId">The rental unit's ID.</param>
/// <param name="Name">The rental unit's name.</param>
/// <param name="Lines">Its utility recovery lines, then the expenses it shares.</param>
/// <param name="Months">Its rental profit in each month, January first.</param>
public sealed record RentalViewDto(
    int Year,
    Guid RentalUnitId,
    string Name,
    IReadOnlyList<RentalViewLineDto> Lines,
    IReadOnlyList<RentalViewMonthDto> Months);

/// <summary>
/// A month of a rental unit's tax-year report, in rand.
/// </summary>
/// <param name="Year">The calendar year the month is in.</param>
/// <param name="Month">The month, from 1 to 12.</param>
/// <param name="Amount">The rental profit: the utility recovery less the rental shares.</param>
/// <param name="Label">"Actual" for a month that is over, "Planned" for the current month or one to come in a year
/// with a budget, "Projected" for one in a year with none.</param>
public sealed record RentalTaxYearMonthDto(int Year, int Month, decimal Amount, string Label);

/// <summary>
/// A rental unit's rental profit for a tax year, March to February.
/// </summary>
/// <param name="StartYear">The calendar year the tax year starts in, in March.</param>
/// <param name="RentalUnitId">The rental unit's ID.</param>
/// <param name="Name">The rental unit's name.</param>
/// <param name="Months">The twelve months, March first.</param>
/// <param name="Total">The twelve months' rental profit added up.</param>
public sealed record RentalTaxYearDto(
    int StartYear,
    Guid RentalUnitId,
    string Name,
    IReadOnlyList<RentalTaxYearMonthDto> Months,
    decimal Total);

/// <summary>
/// How the current month is going.
/// </summary>
/// <param name="Nets">What it is heading for.</param>
/// <param name="Attention">What in the year's budget needs the household.</param>
public sealed record MonthOutlook(ExpectedNets Nets, BudgetAttention Attention);

/// <summary>
/// What a month is heading for, for the household and for each member.
/// </summary>
/// <param name="Household">The household's expected net.</param>
/// <param name="Members">Each member's part of it, by name.</param>
public sealed record ExpectedNets(ExpectedNet Household, IReadOnlyList<MemberExpectedNet> Members);

/// <summary>
/// What a month is heading for, for one member.
/// </summary>
/// <param name="MemberId">The member's ID.</param>
/// <param name="Name">The member's name, or Member for one who hasn't signed in.</param>
/// <param name="Net">Their expected net.</param>
public sealed record MemberExpectedNet(Guid MemberId, string Name, ExpectedNet Net);
