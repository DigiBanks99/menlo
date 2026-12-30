using Menlo.Api.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.Enums;
using Menlo.Lib.GlobalVariables.ValueObjects;

namespace Menlo.Api.Ui.Settings;

/// <summary>
/// Reads the global variables for Settings. A variable gets a few values a year, so it reads them all.
/// </summary>
internal sealed class GlobalVariablesUi(IGlobalVariables variables, MemberHandlers members, TimeProvider time)
{
    /// <summary>The section as it is now.</summary>
    /// <param name="open">The variable whose history is open, or null.</param>
    /// <param name="canEdit">Whether the person may change the values.</param>
    /// <param name="focus">The variable whose name takes focus, or null.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    public async Task<GlobalVariablesModel> SectionAsync(
        GlobalVariableKind? open,
        bool canEdit,
        GlobalVariableKind? focus,
        CancellationToken cancellationToken)
    {
        DateOnly today = BudgetCalendar.Today(time.GetUtcNow());
        IReadOnlyList<MemberDto> names = await members.ListAsync(cancellationToken);

        List<GlobalVariableRow> rows = [];
        foreach (GlobalVariableKind kind in GlobalVariablePresentation.Kinds)
        {
            rows.Add(GlobalVariableRow.For(kind, await variables.HistoryAsync(kind, cancellationToken), names, today, canEdit, kind == open, kind == focus));
        }

        return new GlobalVariablesModel(rows);
    }

    /// <summary>The form that adds a value, as it opens.</summary>
    public async Task<GlobalVariableFormModel> AddFormAsync(GlobalVariableKind kind, CancellationToken cancellationToken)
    {
        // The nulls are cast: a null that becomes a GlobalVariable first is a value that no switch over the union matches.
        // No arm for a number that isn't a kind: CS8509 then makes a new kind without an arm an error.
#pragma warning disable CS8524
        GlobalVariable? start = kind switch
        {
            GlobalVariableKind.InterestRate or GlobalVariableKind.InflationRate => (GlobalVariable?)null,
            // Whoever changes one member's increases keeps the others'
            GlobalVariableKind.SalaryIncrease => (await variables.GetAsync<SalaryIncrease>(on: null, cancellationToken))?.Value is { } salary ? salary : (GlobalVariable?)null
        };
#pragma warning restore CS8524
        DateOnly date = GlobalVariablePresentation.SuggestedDate(kind, BudgetCalendar.Today(time.GetUtcNow()));
        return await AddFormAsync(kind, GlobalVariableTyped.For(start, date), cancellationToken);
    }

    /// <summary>The form that adds a value, with what was typed.</summary>
    public async Task<GlobalVariableFormModel> AddFormAsync(GlobalVariableKind kind, GlobalVariableTyped typed, CancellationToken cancellationToken) =>
        GlobalVariableFormModel.Add(kind, typed, await members.ListAsync(cancellationToken));

    /// <summary>The form that corrects a value, filled in with it.</summary>
    public Task<GlobalVariableFormModel> EditFormAsync(GlobalVariableEntry entry, CancellationToken cancellationToken) =>
        EditFormAsync(entry, GlobalVariableTyped.For(entry.Value, entry.CountsFrom, entry.Version), cancellationToken);

    /// <summary>The form that corrects a value, with what was typed.</summary>
    public async Task<GlobalVariableFormModel> EditFormAsync(GlobalVariableEntry entry, GlobalVariableTyped typed, CancellationToken cancellationToken) =>
        GlobalVariableFormModel.Edit(entry, typed, await members.ListAsync(cancellationToken));

    /// <summary>A value and the history it is in, or null when it doesn't exist.</summary>
    public async Task<(GlobalVariableEntry Entry, IReadOnlyList<GlobalVariableEntry> History)?> FindAsync(
        GlobalVariableValueId id,
        CancellationToken cancellationToken)
    {
        foreach (GlobalVariableKind kind in GlobalVariablePresentation.Kinds)
        {
            IReadOnlyList<GlobalVariableEntry> history = await variables.HistoryAsync(kind, cancellationToken);
            if (history.FirstOrDefault(entry => entry.Id == id) is { } found)
            {
                return (found, history);
            }
        }

        return null;
    }
}
