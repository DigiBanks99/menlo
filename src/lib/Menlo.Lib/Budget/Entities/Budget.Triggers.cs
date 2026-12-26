using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// The budget's triggers: things the household expects to happen, each with a month that can move.
/// </summary>
public sealed partial class Budget
{
    private readonly List<Trigger> _triggers = [];

    /// <summary>
    /// Gets the budget's triggers, expected and realized.
    /// </summary>
    public IReadOnlyCollection<Trigger> Triggers => _triggers.AsReadOnly();

    /// <summary>
    /// Gets the month each of the budget's triggers is expected in. Who pays and a rental unit's share are worked out
    /// against it, so it is what <see cref="Line.PayersFor"/> and <see cref="Line.RentalShareFor"/> are given.
    /// </summary>
    public IReadOnlyDictionary<TriggerId, int> TriggerMonths => _triggers.ToDictionary(t => t.Id, t => t.ExpectedMonth);

    /// <summary>
    /// Adds a trigger that is still expected, in a month that is the current month or later.
    /// </summary>
    /// <param name="name">The trigger's name. Spaces around it are trimmed.</param>
    /// <param name="expectedMonth">The month, from 1 to 12, it is expected in. It can't be before the current month.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>The new trigger, or why it can't be added: its name is blank or too long, or the month isn't a month of
    /// the year or is frozen.</returns>
    public Result<Trigger, BudgetError> AddTrigger(string? name, int expectedMonth, DateOnly currentMonth)
    {
        if (!TextRule.TryTrim(name, Trigger.MaxNameLength, out string? trimmed))
        {
            return new InvalidTriggerNameError(name);
        }

        UnitResult<BudgetError> month = CheckTriggerMonth(expectedMonth, currentMonth);
        if (month.IsFailure)
        {
            return month.Error;
        }

        Trigger trigger = Trigger.Create(Id, trimmed, expectedMonth);
        _triggers.Add(trigger);
        AddDomainEvent(new TriggerAddedEvent(Id, trigger.Id, expectedMonth));

        return trigger;
    }

    /// <summary>
    /// Renames a trigger, moves it to another month, or both. Moving it is a commit: the lines whose conditional changes
    /// follow the trigger are recalculated from the current month onwards, and months before it keep what they
    /// planned. The trigger keeps its ID and its state. Nothing changes unless every change is allowed.
    /// </summary>
    /// <param name="triggerId">The trigger to change.</param>
    /// <param name="name">The new name, or <see langword="null"/> to keep the name.</param>
    /// <param name="expectedMonth">The new month, from 1 to 12, or <see langword="null"/> to keep the month. It can't be
    /// before the current month.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>The changed trigger, or why it can't change: the budget has no such trigger, the name is blank or too
    /// long, or the month isn't a month of the year or is frozen.</returns>
    public Result<Trigger, BudgetError> UpdateTrigger(
        TriggerId triggerId,
        string? name,
        int? expectedMonth,
        DateOnly currentMonth)
    {
        Trigger? trigger = _triggers.Find(t => t.Id == triggerId);
        if (trigger is null)
        {
            return new TriggerNotFoundError(triggerId);
        }

        string? trimmed = null;
        if (name is not null && !TextRule.TryTrim(name, Trigger.MaxNameLength, out trimmed))
        {
            return new InvalidTriggerNameError(name);
        }

        if (expectedMonth is { } month)
        {
            UnitResult<BudgetError> checkedMonth = CheckTriggerMonth(month, currentMonth);
            if (checkedMonth.IsFailure)
            {
                return checkedMonth.Error;
            }
        }

        bool renamed = trimmed is not null && trimmed != trigger.Name;
        bool moved = expectedMonth is { } to && to != trigger.ExpectedMonth;

        // The triggered effects move with the trigger, so the lines' rental units mustn't end up with more than all of a line
        if (moved)
        {
            Dictionary<TriggerId, int> after = new(TriggerMonths) { [triggerId] = expectedMonth!.Value };
            int firstOpen = BudgetCalendar.FirstOpenMonth(Year, currentMonth);
            if (_lines.Exists(l => l.TriggeredRentalShares.Any(s => s.TriggerId == triggerId) && !l.RentalSharesFitWhen(after, firstOpen)))
            {
                return new InvalidRentalShareError("A line's rental shares can't add up to more than 100 percent in any month.");
            }
        }

        ChangeTrigger(trigger, renamed ? trimmed : null, moved ? expectedMonth : null, currentMonth);
        if (moved)
        {
            // Moving a trigger is a commit: the lines that follow it are recalculated from the current month
            foreach (Line line in _lines.Where(l => l.ConditionalChanges.Any(c => c.TriggerId == triggerId)))
            {
                Replan(line, currentMonth);
            }
        }

        return trigger;
    }

    // Renames or moves a trigger once it is checked, without recalculating the lines that follow it. The months before
    // the current one keep who paid and each unit's share, wherever the trigger has gone
    private void ChangeTrigger(Trigger trigger, string? name, int? month, DateOnly currentMonth)
    {
        if (name is not null)
        {
            trigger.Rename(name);
        }

        if (month is { } to)
        {
            IReadOnlyDictionary<TriggerId, int> before = TriggerMonths;
            List<(Line Line, Line.FrozenMonths Frozen)> followers =
            [
                .. _lines
                    .Where(l => l.TriggeredPayers.Any(p => p.TriggerId == trigger.Id) || l.TriggeredRentalShares.Any(s => s.TriggerId == trigger.Id))
                    .Select(l => (l, l.Freeze(Year, currentMonth, before)))
            ];
            trigger.MoveTo(to);
            foreach ((Line line, Line.FrozenMonths frozen) in followers)
            {
                line.KeepFrozen(frozen, TriggerMonths);
            }
        }

        if (name is not null || month is not null)
        {
            AddDomainEvent(new TriggerChangedEvent(Id, trigger.Id, trigger.ExpectedMonth));
        }
    }

    /// <summary>
    /// Marks a trigger as happened. It doesn't move the trigger's month and doesn't change the plan by itself. Realizing
    /// a trigger that has already happened changes nothing.
    /// </summary>
    /// <param name="triggerId">The trigger.</param>
    /// <returns>The trigger, or why it can't be realized: the budget has no such trigger.</returns>
    public Result<Trigger, BudgetError> RealizeTrigger(TriggerId triggerId)
    {
        Trigger? trigger = _triggers.Find(t => t.Id == triggerId);
        if (trigger is null)
        {
            return new TriggerNotFoundError(triggerId);
        }

        if (trigger.State == TriggerState.Expected)
        {
            trigger.Realize();
            AddDomainEvent(new TriggerRealizedEvent(Id, triggerId));
        }

        return trigger;
    }

    /// <summary>
    /// Puts a trigger that has happened back to expected. Its name, month and effects stay and the plan doesn't change,
    /// since the state isn't read by it. A trigger that is already expected changes nothing, and one whose month has
    /// passed can be put back and keeps its month. A budget with no open month can't change its triggers.
    /// </summary>
    /// <param name="triggerId">The trigger.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>The trigger, or why it can't be put back: the budget has no such trigger, or its year is closed.</returns>
    public Result<Trigger, BudgetError> UnrealizeTrigger(TriggerId triggerId, DateOnly currentMonth)
    {
        Trigger? trigger = _triggers.Find(t => t.Id == triggerId);
        if (trigger is null)
        {
            return new TriggerNotFoundError(triggerId);
        }

        if (BudgetCalendar.FirstOpenMonth(Year, currentMonth) > PlanCalculator.MonthsInYear)
        {
            return new TriggerYearClosedError(Year);
        }

        if (trigger.State == TriggerState.Realized)
        {
            trigger.Unrealize();
            AddDomainEvent(new TriggerUnrealizedEvent(Id, triggerId));
        }

        return trigger;
    }

    /// <summary>
    /// Removes a trigger from the budget, for good. A trigger that has effects can't go: conditional changes, triggered
    /// who-pays changes, triggered rental shares and the proposals' changes that use it have to be removed first. The
    /// refusal names the lines and proposals.
    /// </summary>
    /// <param name="triggerId">The trigger to remove.</param>
    /// <returns>Nothing on success, or why it can't be removed: the budget has no such trigger, or effects still follow
    /// it.</returns>
    public UnitResult<BudgetError> RemoveTrigger(TriggerId triggerId)
    {
        Trigger? trigger = _triggers.Find(t => t.Id == triggerId);
        if (trigger is null)
        {
            return new TriggerNotFoundError(triggerId);
        }

        string[] lines = Names(_lines.Where(l => l.HasEffectsOf(triggerId)).Select(l => l.Name));
        string[] proposals = Names(_proposals.Where(p => p.Changes.Any(c => c.TriggerId == triggerId)).Select(p => p.Name));
        if (lines.Length > 0 || proposals.Length > 0)
        {
            return new TriggerHasEffectsError(triggerId, trigger.Name, lines, proposals);
        }

        _triggers.Remove(trigger);
        AddDomainEvent(new TriggerRemovedEvent(Id, triggerId));

        return UnitResult.Success<BudgetError>();

        static string[] Names(IEnumerable<string> names) =>
            [.. names.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
    }

    private UnitResult<BudgetError> CheckTriggerMonth(int month, DateOnly currentMonth)
    {
        if (month is < 1 or > PlanCalculator.MonthsInYear)
        {
            return new InvalidMonthError(month);
        }

        return BudgetCalendar.StateOf(Year, month, currentMonth) == BudgetMonthState.Frozen
            ? new TriggerMonthFrozenError(month)
            : UnitResult.Success<BudgetError>();
    }
}
