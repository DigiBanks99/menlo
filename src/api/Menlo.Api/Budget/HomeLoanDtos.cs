using Menlo.Lib.Budget.Entities;

namespace Menlo.Api.Budget;

/// <summary>
/// A year's home loan as its page reads it: the loan, or what is needed to set one up.
/// </summary>
/// <param name="Year">The budget's year.</param>
/// <param name="Loan">The loan, or <see langword="null"/> when the budget has none.</param>
/// <param name="Setup">What the setup form offers, or <see langword="null"/> when the budget has a loan.</param>
public sealed record HomeLoanPageDto(int Year, HomeLoanDto? Loan, HomeLoanSetupDto? Setup);

/// <summary>
/// The home loan as it stands now.
/// </summary>
/// <param name="Owed">What is owed at the end of <paramref name="OwedAtEndOf"/>, the last month that is over.</param>
/// <param name="OwedAtEndOf">That month, as its first day.</param>
/// <param name="Rate">The interest rate that counts now, or on the loan's first day when that is still to come.</param>
/// <param name="RateFrom">The date the rate counts from.</param>
/// <param name="RateInSettings">Whether the global variables have an interest rate for that day. Without one the loan keeps
/// the last rate it had.</param>
/// <param name="Repayment">The next month's repayment in this year, or <see langword="null"/> when the year has no month
/// left that the loan plans.</param>
/// <param name="RepaymentMonth">The month of that repayment, as its first day.</param>
/// <param name="MonthsLeft">The months left after <paramref name="OwedAtEndOf"/>.</param>
/// <param name="LastMonth">The month that clears the loan, as its first day.</param>
/// <param name="Lines">The lines it uses, in the order of their kinds.</param>
/// <param name="Months">The loan's months in this year, the first one first.</param>
/// <param name="ExtraPayments">The extra payments recorded in this year since the loan's first day, the first one
/// first.</param>
/// <param name="ExtraPaymentsCategories">The categories that hold the extra payments line, the top-level one first. Empty
/// when the loan has no such line.</param>
/// <param name="Withdrawals">The withdrawals, the first one first.</param>
/// <param name="WithdrawalDays">The days a withdrawal can have, or <see langword="null"/> when the loan starts later.</param>
public sealed record HomeLoanDto(
    decimal Owed,
    DateOnly OwedAtEndOf,
    decimal Rate,
    DateOnly RateFrom,
    bool RateInSettings,
    decimal? Repayment,
    DateOnly? RepaymentMonth,
    int MonthsLeft,
    DateOnly LastMonth,
    IReadOnlyList<HomeLoanLineDto> Lines,
    IReadOnlyList<HomeLoanMonthDto> Months,
    IReadOnlyList<HomeLoanExtraPaymentDto> ExtraPayments,
    IReadOnlyList<Guid> ExtraPaymentsCategories,
    IReadOnlyList<HomeLoanWithdrawalDto> Withdrawals,
    HomeLoanDaysDto? WithdrawalDays);

/// <summary>
/// An extra payment that is recorded on the home loan's line for them.
/// </summary>
/// <param name="Date">The day it was paid.</param>
/// <param name="Amount">The amount, below zero when it was paid back.</param>
public sealed record HomeLoanExtraPaymentDto(DateOnly Date, decimal Amount);

/// <summary>
/// Money that was drawn from the home loan.
/// </summary>
/// <param name="Id">The withdrawal's ID.</param>
/// <param name="Date">The day it was drawn.</param>
/// <param name="Amount">The amount.</param>
public sealed record HomeLoanWithdrawalDto(Guid Id, DateOnly Date, decimal Amount);

/// <summary>
/// A stretch of days.
/// </summary>
/// <param name="First">The first day.</param>
/// <param name="Last">The last day.</param>
public sealed record HomeLoanDaysDto(DateOnly First, DateOnly Last);

/// <summary>
/// A line the home loan uses.
/// </summary>
/// <param name="Kind">What it uses the line for.</param>
/// <param name="LineId">The line's ID.</param>
/// <param name="Name">The line's name.</param>
public sealed record HomeLoanLineDto(HomeLoanLineKind Kind, Guid LineId, string Name);

/// <summary>
/// A month of the home loan.
/// </summary>
/// <param name="Month">The month, as its first day.</param>
/// <param name="Interest">Its interest.</param>
/// <param name="Capital">Its capital.</param>
/// <param name="OwedAtEnd">What is owed at its end.</param>
public sealed record HomeLoanMonthDto(DateOnly Month, decimal Interest, decimal Capital, decimal OwedAtEnd);

/// <summary>
/// What the household can choose from when it sets up the home loan.
/// </summary>
/// <param name="Months">The months at the end of which the loan can be owed, as first days, the first one first.</param>
/// <param name="Problem">Why there is no such month, or <see langword="null"/> when there is one.</param>
/// <param name="Rates">The interest rates of the global variables, the first date first.</param>
/// <param name="Lines">The lines of the budget the loan can use, by name.</param>
/// <param name="Members">The members who can pay.</param>
/// <param name="RentalUnits">The household's rental units.</param>
public sealed record HomeLoanSetupDto(
    IReadOnlyList<DateOnly> Months,
    string? Problem,
    IReadOnlyList<HomeLoanRateDto> Rates,
    IReadOnlyList<HomeLoanLineOptionDto> Lines,
    IReadOnlyList<MemberDto> Members,
    IReadOnlyList<RentalUnitDto> RentalUnits);

/// <summary>An interest rate, from the date it counts.</summary>
/// <param name="Percent">The percentage: 10.25 is 10.25%.</param>
/// <param name="CountsFrom">The date it counts from.</param>
public sealed record HomeLoanRateDto(decimal Percent, DateOnly CountsFrom);

/// <summary>A line the home loan can use.</summary>
/// <param name="Id">The line's ID.</param>
/// <param name="Name">Its name, after its category's: "House > Bond repayment".</param>
public sealed record HomeLoanLineOptionDto(Guid Id, string Name);

/// <summary>
/// What a member gives to set up the home loan. The interest rates come from the global variables.
/// </summary>
/// <param name="Owed">What is owed, after the month's debit order.</param>
/// <param name="OwedAtEndOf">The month at the end of which it is owed.</param>
/// <param name="MonthsLeft">The months left after that month.</param>
/// <param name="Lines">The line for each thing the loan pays. One that is left out has none; the interest and the capital
/// are always there, on a new line when they are left out.</param>
/// <param name="Payers">Who pays for the new lines.</param>
/// <param name="CategoryName">The category for the new lines, or <see langword="null"/> for "Home loan".</param>
/// <param name="RentalUnitId">The rental unit that carries a share of the interest and the homeowner's insurance, or
/// <see langword="null"/> for none.</param>
/// <param name="RentalPercent">The percentage it carries.</param>
public sealed record SetUpHomeLoanRequest(
    decimal Owed,
    DateOnly OwedAtEndOf,
    int MonthsLeft,
    IReadOnlyDictionary<HomeLoanLineKind, HomeLoanLineValue> Lines,
    IReadOnlyList<PayerDto> Payers,
    string? CategoryName = null,
    Guid? RentalUnitId = null,
    decimal RentalPercent = 0m);

/// <summary>
/// Where a line of the home loan comes from.
/// </summary>
/// <param name="LineId">The line the budget has, or <see langword="null"/> for a new one.</param>
/// <param name="Amount">What a new line plans each month, or <see langword="null"/> for nothing yet.</param>
public sealed record HomeLoanLineValue(Guid? LineId = null, decimal? Amount = null);
