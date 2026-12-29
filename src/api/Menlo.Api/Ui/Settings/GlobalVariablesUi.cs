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
        IReadOnlyList<MemberDto> names = open is null ? [] : await members.ListAsync(cancellationToken);

        List<GlobalVariableRow> rows = [];
        foreach (GlobalVariableKind kind in GlobalVariablePresentation.Kinds)
        {
            rows.Add(GlobalVariableRow.For(kind, await variables.HistoryAsync(kind, cancellationToken), names, today, canEdit, kind == open, kind == focus));
        }

        return new GlobalVariablesModel(rows);
    }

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
