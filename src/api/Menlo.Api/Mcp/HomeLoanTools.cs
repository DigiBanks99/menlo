using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Application.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Mcp;

/// <summary>
/// The home loan tools Claude can call, as the member who signed in. A budget has at most one home loan, so they take
/// plain fields instead of the list the other write tools take (<see cref="ToolList"/>).
/// </summary>
[McpServerToolType]
public sealed class HomeLoanTools
{
    private const string YearHelp = "The calendar year, e.g. 2027.";
    private const string VersionHelp = "Required: the budget's version from get_home_loan or get_budget, or from the last answer. If it is missing, or the budget has changed since, the call is refused and nothing is saved.";
    private const string MonthFormat = "yyyy-MM";

    [McpServerTool(Name = "get_home_loan", ReadOnly = true)]
    [Description("Reads a year's home loan. With a loan, loan has what is owed (owed, at the end of the month owedAtEndOf), the interest rate that counts now (rate, since rateFrom), the next repayment (repayment, in repaymentMonth; null when this year has none left), the months left, the last month, the budget lines it uses (lines: kind, lineId, name) and its months in this year (months: interest, capital and what is owed at the end). Without one, loan is null and setup has what set_up_home_loan can use: months (the months at the end of which the loan can be owed; when there are none, problem says why), rates (the interest rates in Settings, each with the date it counts from) and lines (the lines the loan can use). Amounts are rand strings with two decimals. version is the budget's. Call it before set_up_home_loan or remove_home_loan. Fails if the year has no budget.")]
    public static async Task<HomeLoanAnswer> GetHomeLoan(
        BudgetHomeLoanHandlers homeLoans,
        IBudgetContext context,
        [Description(YearHelp)] int year,
        CancellationToken cancellationToken)
    {
        BudgetAggregate budget = await context.LoadBudgetAsync(year, cancellationToken) ?? throw BudgetImport.NoBudget(year);

        return await AnswerAsync(homeLoans, context, budget, cancellationToken);
    }

    [McpServerTool(Name = "set_up_home_loan", ReadOnly = false, Idempotent = false, Destructive = false)]
    [Description("Sets up the year's home loan. Menlo then works out the interest and the capital of every open month after owedAtEndOf from what is owed, the months left and the interest rate. Call get_home_loan first and ask the member for the figures and which lines to use; don't guess them. The interest rate comes from Settings: when none counts on the loan's first day the call is refused with Budget.HomeLoanRateMissing, and the member has to enter one in the Menlo app, because there is no tool for it. A budget line that is used for the interest or the capital keeps its name, category, payers and payments, but loses the amounts, changes and overrides typed on it from the loan's first month, or from the current month when that is later. Ask the member before you use one. New lines go in a category 'Home loan'; when that name is taken by a category with lines, give another categoryName. A budget has one home loan: a second is refused with Budget.HomeLoanExists. To change a loan, remove it with remove_home_loan and set it up again with its lines. Answers as get_home_loan does, with the budget's new version. When it is refused, nothing is saved.")]
    public static async Task<HomeLoanAnswer> SetUpHomeLoan(
        BudgetHomeLoanHandlers homeLoans,
        IBudgetContext context,
        [Description(YearHelp)] int year,
        [Description("What is owed after that month's debit order, as a decimal string in rands with at most two decimal places, such as \"1000000.00\".")] string owed,
        [Description("The month at the end of which it is owed, such as \"2026-12\": one of setup.months in get_home_loan.")] string owedAtEndOf,
        [Description("The months left after that month, from 1 to 480.")] int monthsLeft,
        [Description("Who pays for the new lines: { userId, percent }, with userIds from list_members and whole-number percents adding to 100. An empty list when every line is one the budget has.")] IReadOnlyList<PayerDto> payers,
        [Description("The line for each thing the loan pays: { kind, lineId?, amount? }, each kind once. The interest and the capital are always there, on new lines when they are left out. Another kind that is left out has no line.")] IReadOnlyList<HomeLoanLineItem>? lines = null,
        [Description("The category for the new lines. Leave out for 'Home loan'.")] string? categoryName = null,
        [Description("The rental unit that carries a share of the interest and the homeowner's insurance, from list_rental_units. Give rentalPercent with it. Leave out both for no share.")] Guid? rentalUnitId = null,
        [Description("The percentage the rental unit carries, 0 to 100.")] decimal? rentalPercent = null,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default)
    {
        if ((rentalUnitId is null) != (rentalPercent is null))
        {
            throw new McpException("rentalUnitId and rentalPercent go together: give both, or leave out both.");
        }

        SetUpHomeLoanRequest request = new(
            Field(nameof(owed), () => AmountParser.Parse(owed)),
            Month(owedAtEndOf),
            monthsLeft,
            Lines(lines ?? []),
            payers,
            categoryName,
            rentalUnitId,
            rentalPercent ?? 0m);
        BudgetAggregate budget = await BudgetImport.LoadToChangeAsync(context, year, version, cancellationToken);
        await SaveAsync(() => homeLoans.SetUpAsync(year, request, cancellationToken));

        return await AnswerAsync(homeLoans, context, budget, cancellationToken);
    }

    [McpServerTool(Name = "remove_home_loan", ReadOnly = false, Idempotent = false, Destructive = true)]
    [Description("Removes the year's home loan. Its lines stay, and the interest and the capital keep what they have from the current month as typed amounts, which no longer follow the interest rate. The withdrawals the member added in the Menlo app are deleted with it. The loan's own figures (what is owed, the months left) are gone, so read them with get_home_loan first when you mean to set it up again. A budget without a home loan is refused with Budget.HomeLoanNotFound.")]
    public static async Task<RemovedHomeLoanItem> RemoveHomeLoan(
        BudgetHomeLoanHandlers homeLoans,
        IBudgetContext context,
        [Description(YearHelp)] int year,
        [Description(VersionHelp)] string? version = null,
        CancellationToken cancellationToken = default)
    {
        BudgetAggregate budget = await BudgetImport.LoadToChangeAsync(context, year, version, cancellationToken);
        await SaveAsync(() => homeLoans.RemoveAsync(year, cancellationToken));

        return new RemovedHomeLoanItem(year, context.VersionOf(budget), Removed: true);
    }

    private static async Task SaveAsync(Func<Task<UnitResult<BudgetError>>> save)
    {
        try
        {
            UnitResult<BudgetError> saved = await save();
            if (saved.IsFailure)
            {
                throw new McpException($"{saved.Error.Code}: {ToolList.Reason(saved.Error)} Nothing was saved.");
            }
        }
        catch (Exception exception) when (BudgetConflicts.IsConflict(exception))
        {
            throw BudgetImport.StaleVersionRefused();
        }
    }

    private static async Task<HomeLoanAnswer> AnswerAsync(
        BudgetHomeLoanHandlers homeLoans,
        IBudgetContext context,
        BudgetAggregate budget,
        CancellationToken cancellationToken)
    {
        HomeLoanPageDto page = await homeLoans.GetAsync(budget.Year, cancellationToken) ?? throw BudgetImport.NoBudget(budget.Year);

        return new HomeLoanAnswer(
            budget.Year,
            context.VersionOf(budget),
            page.Loan is { } loan ? ToItem(loan) : null,
            page.Setup is { } setup ? ToItem(setup) : null);
    }

    private static HomeLoanItem ToItem(HomeLoanDto loan) => new(
        Rand(loan.Owed),
        Month(loan.OwedAtEndOf),
        loan.Rate,
        loan.RateFrom,
        loan.Repayment is { } repayment ? Rand(repayment) : null,
        loan.RepaymentMonth is { } month ? Month(month) : null,
        loan.MonthsLeft,
        Month(loan.LastMonth),
        [.. loan.Lines.Select(line => new HomeLoanUsedLineItem(Kind(line.Kind), line.LineId, line.Name))],
        [.. loan.Months.Select(m => new HomeLoanMonthItem(Month(m.Month), Rand(m.Interest), Rand(m.Capital), Rand(m.OwedAtEnd)))]);

    private static HomeLoanSetupItem ToItem(HomeLoanSetupDto setup) => new(
        [.. setup.Months.Select(Month)],
        setup.Problem,
        [.. setup.Rates.Select(rate => new HomeLoanRateItem(rate.Percent, rate.CountsFrom))],
        [.. setup.Lines.Select(line => new HomeLoanLineOptionItem(line.Id, line.Name))]);

    private static Dictionary<HomeLoanLineKind, HomeLoanLineValue> Lines(IReadOnlyList<HomeLoanLineItem> items)
    {
        Dictionary<HomeLoanLineKind, HomeLoanLineValue> lines = [];
        for (int position = 0; position < items.Count; position++)
        {
            string field = $"lines[{position}]";
            HomeLoanLineItem item = items[position] ?? throw new McpException($"{field} is empty.");
            HomeLoanLineKind kind = Kind(field, item.Kind);
            if (item is { LineId: not null, Amount: not null })
            {
                throw new McpException($"{field} has a lineId and an amount. An amount is only for a new line; a line the budget has keeps its own.");
            }

            if (item.Amount is not null && kind is HomeLoanLineKind.Interest or HomeLoanLineKind.Capital)
            {
                throw new McpException($"{field}.amount: the loan works out the {item.Kind}, so it takes no amount.");
            }

            decimal? amount = item.Amount is { } text ? Field($"{field}.amount", () => AmountParser.Parse(text)) : null;
            if (!lines.TryAdd(kind, new HomeLoanLineValue(item.LineId, amount)))
            {
                throw new McpException($"{field}.kind: {Kind(kind)} is in the list more than once.");
            }
        }

        return lines;
    }

    private static HomeLoanLineKind Kind(string field, string? text)
    {
        foreach (HomeLoanLineKind kind in Enum.GetValues<HomeLoanLineKind>())
        {
            if (string.Equals(Kind(kind), text?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return kind;
            }
        }

        throw new McpException($"{field}.kind: '{text}' isn't a kind of line. Use {string.Join(", ", Enum.GetValues<HomeLoanLineKind>().Select(Kind))}.");
    }

    private static string Kind(HomeLoanLineKind kind) => JsonNamingPolicy.CamelCase.ConvertName(kind.ToString());

    private static decimal Field(string name, Func<decimal> parse)
    {
        try
        {
            return parse();
        }
        catch (McpException exception)
        {
            throw new McpException($"{name}: {exception.Message}");
        }
    }

    private static DateOnly Month(string? text) =>
        DateOnly.TryParseExact(text, MonthFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly month)
            ? month
            : throw new McpException($"owedAtEndOf: '{text}' isn't a month. Use a year and a month, such as \"2026-12\".");

    private static string Month(DateOnly month) => month.ToString(MonthFormat, CultureInfo.InvariantCulture);

    private static string Rand(decimal amount) => amount.ToString("F2", CultureInfo.InvariantCulture);
}

/// <summary>One line of <c>set_up_home_loan</c>: <c>{ kind, lineId?, amount? }</c>.</summary>
public sealed record HomeLoanLineItem(
    [property: Description("'interest', 'capital', 'extraPayments', 'homeownersInsurance', 'bondInsurance' or 'monthlyFee'.")] string? Kind,
    [property: Description("The budget's line to use, from setup.lines in get_home_loan. Leave out for a new line.")] Guid? LineId = null,
    [property: Description("What a new line has each month, as a decimal string in rands, such as \"300.00\". Not for the interest, the capital or a line with a lineId.")] string? Amount = null);

/// <summary>A year's home loan, or what is needed to set one up, as <c>get_home_loan</c> answers it.</summary>
public sealed record HomeLoanAnswer(int Year, string Version, HomeLoanItem? Loan, HomeLoanSetupItem? Setup);

/// <summary>The home loan as it stands now.</summary>
public sealed record HomeLoanItem(
    string Owed,
    string OwedAtEndOf,
    decimal Rate,
    DateOnly RateFrom,
    string? Repayment,
    string? RepaymentMonth,
    int MonthsLeft,
    string LastMonth,
    IReadOnlyList<HomeLoanUsedLineItem> Lines,
    IReadOnlyList<HomeLoanMonthItem> Months);

/// <summary>A line the home loan uses.</summary>
public sealed record HomeLoanUsedLineItem(string Kind, Guid LineId, string Name);

/// <summary>A month of the home loan.</summary>
public sealed record HomeLoanMonthItem(string Month, string Interest, string Capital, string OwedAtEnd);

/// <summary>What the member can choose from to set up the home loan.</summary>
public sealed record HomeLoanSetupItem(
    IReadOnlyList<string> Months,
    string? Problem,
    IReadOnlyList<HomeLoanRateItem> Rates,
    IReadOnlyList<HomeLoanLineOptionItem> Lines);

/// <summary>An interest rate in Settings, from the date it counts.</summary>
public sealed record HomeLoanRateItem(decimal Percent, DateOnly CountsFrom);

/// <summary>A line the home loan can use.</summary>
public sealed record HomeLoanLineOptionItem(Guid LineId, string Name);

/// <summary>What <c>remove_home_loan</c> answers: the budget's new version, and that its loan is gone.</summary>
public sealed record RemovedHomeLoanItem(int Year, string Version, bool Removed);
