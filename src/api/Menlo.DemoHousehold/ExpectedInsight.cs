using Menlo.Lib.Insights;

namespace Menlo.DemoHousehold;

/// <summary>
/// An insight the household must give. The list is written by hand, so that a wrong rule can't agree with itself.
/// </summary>
/// <param name="YearsAgo">The year it is for: 0 is the current year.</param>
/// <param name="Kind">The kind of insight.</param>
/// <param name="About">The line, the merchant for <see cref="InsightKind.NoLineForIt"/>, or <see cref="AllCosts"/>.</param>
/// <param name="Effect">Its effect in rand.</param>
/// <param name="Member">The member behind a rise or an income below plan, or null for the other kinds.</param>
public sealed record ExpectedInsight(int YearsAgo, InsightKind Kind, string About, decimal Effect, string? Member = null)
{
    /// <summary>What <see cref="InsightKind.CostsOutgrowIncome"/> is about.</summary>
    public const string AllCosts = "All costs";

    /// <summary>Lines that are exactly on plan in a year.</summary>
    internal static IEnumerable<ExpectedInsight> OnPlan(int yearsAgo, params string[] lines) =>
        lines.Select(line => new ExpectedInsight(yearsAgo, InsightKind.GoingWell, line, 0m));
}
