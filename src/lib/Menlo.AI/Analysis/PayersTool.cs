using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.Extensions.AI;
using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Menlo.AI.Analysis;

/// <summary>
/// The tool the agent reads who pays for a line with: the line's payers and their shares in the first open month, each
/// change of who pays after it starts, and the household members who could take over. The model names a line by the
/// short key (L1, L2) it was offered, so it can't name a line that isn't there, and every figure comes from the line.
/// </summary>
/// <param name="budget">The budget.</param>
/// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
/// <param name="lines">The lines the agent was offered, by key.</param>
/// <param name="members">The members, by name, who could pay.</param>
/// <param name="lookups">Where each answer is recorded, for the proposal tool to check a change of who pays against.</param>
public sealed class PayersTool(
    Menlo.Lib.Budget.Entities.Budget budget,
    DateOnly currentMonth,
    IReadOnlyDictionary<string, LineId> lines,
    IReadOnlyDictionary<UserId, string> members,
    PayerLookups? lookups = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>
    /// Gets the tool's function, for the agent to call.
    /// </summary>
    public AIFunction Function => AIFunctionFactory.Create(LinePayers, "line_payers");

    /// <summary>
    /// Reads who pays for a line.
    /// </summary>
    /// <param name="line">The line key, such as L1.</param>
    /// <returns>JSON: the payers and shares from the first open month, the changes of who pays after it, and the members
    /// who don't pay then, or an error when the line isn't one the agent was offered.</returns>
    [Description("Read who pays for a line: its payers and their percentage shares from the first open month, any change of who pays that starts later, and the household members who could take over. Shares are whole percentages that add up to 100.")]
    public string LinePayers([Description("The line key, such as L1")] string line)
    {
        string key = line?.Trim() ?? string.Empty;
        if (!lines.TryGetValue(key, out LineId id) || budget.Lines.FirstOrDefault(l => l.Id == id) is not { } found)
        {
            return Serialize(new Error("error", $"There is no line {line}. Use one of the keys you were given."));
        }

        int firstOpen = Math.Min(BudgetCalendar.FirstOpenMonth(budget.Year, currentMonth), PlanCalculator.MonthsInYear);
        IReadOnlyList<Payer> current = found.PayersFor(firstOpen, budget.TriggerMonths);
        HashSet<UserId> paying = [.. current.Select(p => p.UserId)];
        IReadOnlyList<int> laterMonths =
        [
            .. found.PayerChanges
                .Select(c => c.FromMonth)
                .Concat(found.TriggeredPayerChanges
                    .Where(c => budget.TriggerMonths.ContainsKey(c.TriggerId))
                    .Select(c => budget.TriggerMonths[c.TriggerId]))
                .Where(month => month > firstOpen)
                .Distinct()
                .Order()
        ];
        lookups?.Record(
            id,
            current.Select(p => p.UserId)
                .Concat(laterMonths.SelectMany(m => found.PayersFor(m, budget.TriggerMonths).Select(p => p.UserId)))
                .Concat(members.Keys.Where(m => !paying.Contains(m))));

        return Serialize(new Answer(
            "ok",
            key,
            found.Name,
            found.Direction.ToString(),
            firstOpen,
            Shares(current),
            [.. laterMonths.Select(m => new Change(m, Shares(found.PayersFor(m, budget.TriggerMonths))))],
            [.. members.Where(m => !paying.Contains(m.Key)).Select(m => m.Value).Order()]));
    }

    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Json);

    private IReadOnlyList<Share> Shares(IEnumerable<Payer> payers) =>
        [.. payers.Select(p => new Share(members.TryGetValue(p.UserId, out string? name) ? name : p.UserId.Value.ToString(), p.Percent))];

    private sealed record Share(string Member, int Percent);

    private sealed record Change(int FromMonth, IReadOnlyList<Share> Payers);

    private sealed record Error(string Status, string Message);

    private sealed record Answer(
        string Status,
        string Line,
        string Name,
        string Direction,
        int FromMonth,
        IReadOnlyList<Share> Payers,
        IReadOnlyList<Change> LaterChanges,
        IReadOnlyList<string> CouldTakeOver);
}
