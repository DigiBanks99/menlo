using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Home;

/// <summary>
/// A line that is worse than plan.
/// </summary>
/// <param name="LineId">The line's ID.</param>
/// <param name="Name">The line's name.</param>
/// <param name="Judgement">How it is doing: its band and what is off, as the month table has them.</param>
/// <param name="Categories">The categories to open to see its row, the top-level one first.</param>
/// <param name="PayslipId">The payslip whose net pay it is, or <see langword="null"/> for any other line.</param>
public sealed record LineOffPlan(
    LineId LineId,
    string Name,
    LineJudgement Judgement,
    IReadOnlyList<CategoryId> Categories,
    PayslipId? PayslipId = null);

/// <summary>
/// A suggestion of the agent's that waits for the household to decide.
/// </summary>
/// <param name="ProposalId">The suggestion's ID.</param>
/// <param name="Name">The suggestion's name.</param>
/// <param name="Reason">Why the agent made it.</param>
/// <param name="Band">How the line it is about is doing.</param>
public sealed record OpenSuggestion(ProposalId ProposalId, string Name, string Reason, VarianceBand Band);

/// <summary>
/// A trigger that is still expected after its month.
/// </summary>
/// <param name="TriggerId">The trigger's ID.</param>
/// <param name="Name">The trigger's name.</param>
/// <param name="Month">The month, from 1 to 12, it was expected in.</param>
public sealed record OverdueTrigger(TriggerId TriggerId, string Name, int Month);

/// <summary>
/// What in a year's budget needs the household: the triggers whose month has passed, the agent's suggestions and the
/// lines that are off plan. A line is there once: as the newest suggestion about it, or as itself when it has none.
/// </summary>
/// <param name="Triggers">The overdue triggers, the earliest month first.</param>
/// <param name="Suggestions">The suggestions: those about a line that is off plan by how far off it is for the year to
/// date, the largest first, and then the others, the newest first.</param>
/// <param name="Lines">The lines that are off plan and have no suggestion, in the same order.</param>
public sealed record BudgetAttention(
    IReadOnlyList<OverdueTrigger> Triggers,
    IReadOnlyList<OpenSuggestion> Suggestions,
    IReadOnlyList<LineOffPlan> Lines)
{
    /// <summary>
    /// Finds what needs the household, judging the lines as the month table of the current month does.
    /// </summary>
    /// <param name="budget">The year's budget: the stored plan, without a preview.</param>
    /// <param name="actuals">What the year's payments add up to.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    public static BudgetAttention Of(Budget.Entities.Budget budget, Actuals actuals, DateOnly currentMonth)
    {
        MonthTable table = MonthTable.Build(budget.Year, currentMonth.Month, currentMonth, budget.Categories, budget.Lines, actuals);
        Dictionary<LineId, MonthTableLine> offPlan = table.Lines.Where(line => !line.Band.IsFine).ToDictionary(line => line.LineId);

        Proposal[] newest =
        [
            .. budget.Proposals
                .Where(proposal => proposal.IsSuggestion)
                .OrderByDescending(proposal => proposal.CreatedAt)
                .ThenBy(proposal => proposal.Id.Value)
                .DistinctBy(proposal => proposal.SuggestedLineId)
        ];
        HashSet<LineId> suggested = [.. newest.Select(proposal => proposal.SuggestedLineId).OfType<LineId>()];

        return new BudgetAttention(
            [
                .. budget.Triggers
                    .Where(trigger => trigger.State == TriggerState.Expected
                        && BudgetCalendar.StateOf(budget.Year, trigger.ExpectedMonth, currentMonth) == BudgetMonthState.Frozen)
                    .OrderBy(trigger => trigger.ExpectedMonth)
                    .ThenBy(trigger => trigger.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(trigger => new OverdueTrigger(trigger.Id, trigger.Name, trigger.ExpectedMonth))
            ],
            [
                .. newest
                    .Select(proposal => (Proposal: proposal, Line: proposal.SuggestedLineId is { } id ? offPlan.GetValueOrDefault(id) : null))
                    .OrderByDescending(entry => entry.Line is not null)
                    .ThenByDescending(entry => entry.Line is { } line ? WorseBy(line) : 0m)
                    .Select(entry => new OpenSuggestion(
                        entry.Proposal.Id,
                        entry.Proposal.Name,
                        entry.Proposal.Reason ?? string.Empty,
                        entry.Line?.Band ?? VarianceBand.NotKnown))
            ],
            [
                .. offPlan.Values
                    .Where(line => !suggested.Contains(line.LineId))
                    .OrderByDescending(WorseBy)
                    .ThenBy(line => line.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(line => LineOf(budget, line))
            ]);
    }

    // How much the year to date is worse than plan: more spent, or less received
    private static decimal WorseBy(MonthTableLine line) =>
        (line.YearToDateActual - line.YearToDatePlanned) * (line.Direction == LineDirection.Income ? -1m : 1m);

    // A payslip's row sits in the category of its earnings, and net pay has no row of its own
    private static LineOffPlan LineOf(Budget.Entities.Budget budget, MonthTableLine line)
    {
        Payslip? payslip = budget.Payslips.FirstOrDefault(payslip => payslip.NetPayLineId == line.LineId);
        CategoryId shownIn = budget.Lines
            .Where(other => payslip is not null && other.PayslipId == payslip.Id && other.PayslipKind == PayslipKind.Earning)
            .OrderBy(other => other.Name)
            .FirstOrDefault()?.CategoryId ?? line.CategoryId;
        CategoryId? parent = budget.Categories.First(category => category.Id == shownIn).ParentId;

        return new LineOffPlan(
            line.LineId,
            line.Name,
            new LineJudgement(line.Band, line.Text),
            parent is { } top ? [top, shownIn] : [shownIn],
            payslip?.Id);
    }
}
