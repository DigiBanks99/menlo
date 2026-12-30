using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Menlo.Lib.Statements.Entities;

namespace Menlo.DemoHousehold;

/// <summary>
/// A made-up household with four complete years and the current one up to the end of last month.
/// </summary>
/// <param name="CurrentYear">The current year, which <see cref="ExpectedInsight.YearsAgo"/> counts back from.</param>
/// <param name="Members">Its two members.</param>
/// <param name="Budgets">A budget for each year, the oldest first. Each is copied from the one before it.</param>
/// <param name="Payments">Everything that was recorded.</param>
/// <param name="Statements">The statements of its two cheque accounts and its credit card, all finished.</param>
/// <param name="Inflation">The inflation of each year, from 1 January.</param>
/// <param name="Expected">The insights it must give in each year, when it is built for <see cref="TestDate"/>.</param>
/// <param name="Quiet">What must not give an insight, except that it goes well where that is true.</param>
public sealed record MadeUpHousehold(
    int CurrentYear,
    IReadOnlyList<User> Members,
    IReadOnlyList<Budget> Budgets,
    IReadOnlyList<Payment> Payments,
    IReadOnlyList<Statement> Statements,
    IReadOnlyList<Dated<InflationRate>> Inflation,
    IReadOnlyList<ExpectedInsight> Expected,
    IReadOnlyList<QuietCase> Quiet)
{
    /// <summary>
    /// The date that tests build it for, so that they don't change with the calendar. <see cref="Expected"/> has the
    /// figures of this date.
    /// </summary>
    public static readonly DateOnly TestDate = new(2028, 10, 10);

    /// <summary>
    /// Builds the household for tuning the rules and the model's texts.
    /// </summary>
    /// <param name="today">The date it is as of.</param>
    public static MadeUpHousehold Tuning(DateOnly today) => new HouseholdBuilder(TuningHousehold.Script, today).Build();

    /// <summary>
    /// Builds the household that is kept apart from tuning. It has the same scenarios, with other names, amounts and
    /// months.
    /// </summary>
    /// <param name="today">The date it is as of.</param>
    public static MadeUpHousehold KeptApart(DateOnly today) => new HouseholdBuilder(KeptApartHousehold.Script, today).Build();
}
