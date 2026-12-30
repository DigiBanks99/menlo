using Menlo.Api.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.ValueObjects;
using System.Globalization;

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
        GlobalVariableUi? open,
        bool canEdit,
        GlobalVariableUi? focus,
        CancellationToken cancellationToken)
    {
        DateOnly today = BudgetCalendar.Today(time.GetUtcNow());
        IReadOnlyList<MemberDto> names = await members.ListAsync(cancellationToken);

        List<GlobalVariableRow> rows = [];
        foreach (GlobalVariableUi variable in GlobalVariableUi.All)
        {
            rows.Add(GlobalVariableRow.For(variable, await variables.HistoryAsync(variable.Kind, cancellationToken), names, today, canEdit, variable == open, variable == focus));
        }

        return new GlobalVariablesModel(rows);
    }

    /// <summary>The form that adds a value, as it opens.</summary>
    public async Task<GlobalVariableFormModel> AddFormAsync(GlobalVariableUi variable, CancellationToken cancellationToken) =>
        GlobalVariableFormModel.Add(
            variable,
            await variable.StartAsync(variables, cancellationToken),
            GlobalVariableFormModel.Field(variable.SuggestedDate(BudgetCalendar.Today(time.GetUtcNow()))),
            await members.ListAsync(cancellationToken));

    /// <summary>The form that adds a value, with what was sent.</summary>
    public async Task<GlobalVariableFormModel> AddFormAsync(GlobalVariableUi variable, IFormCollection sent, CancellationToken cancellationToken) =>
        GlobalVariableFormModel.Add(variable, variable.Read(sent), CountsFrom(sent), await members.ListAsync(cancellationToken));

    /// <summary>The form that corrects a value, filled in with it.</summary>
    public async Task<GlobalVariableFormModel> EditFormAsync(GlobalVariableEntry entry, CancellationToken cancellationToken) =>
        GlobalVariableFormModel.Edit(
            entry,
            GlobalVariableInput.For(entry.Value),
            GlobalVariableFormModel.Field(entry.CountsFrom),
            entry.Version,
            await members.ListAsync(cancellationToken));

    /// <summary>The form that corrects a value, with what was sent.</summary>
    public async Task<GlobalVariableFormModel> EditFormAsync(GlobalVariableEntry entry, IFormCollection sent, CancellationToken cancellationToken) =>
        GlobalVariableFormModel.Edit(
            entry,
            GlobalVariableUi.Of(entry.Value).Read(sent),
            CountsFrom(sent),
            uint.TryParse(sent[GlobalVariableFormModel.VersionField], CultureInfo.InvariantCulture, out uint version) ? version : 0,
            await members.ListAsync(cancellationToken));

    /// <summary>A value and the history it is in, or null when it doesn't exist.</summary>
    public async Task<(GlobalVariableEntry Entry, IReadOnlyList<GlobalVariableEntry> History)?> FindAsync(
        GlobalVariableValueId id,
        CancellationToken cancellationToken)
    {
        foreach (GlobalVariableUi variable in GlobalVariableUi.All)
        {
            IReadOnlyList<GlobalVariableEntry> history = await variables.HistoryAsync(variable.Kind, cancellationToken);
            if (history.FirstOrDefault(entry => entry.Id == id) is { } found)
            {
                return (found, history);
            }
        }

        return null;
    }

    private static string CountsFrom(IFormCollection sent) => sent[GlobalVariableFormModel.CountsFromField].ToString();
}
