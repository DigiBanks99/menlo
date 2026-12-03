using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// What the side rail's Proposals section shows: the year's proposals by name, and the form that creates one.
/// </summary>
/// <param name="Items">The proposals; empty while there are none.</param>
/// <param name="Add">The form that creates a proposal.</param>
/// <param name="Empty">What the list says while it is empty, or null while there are proposals.</param>
public sealed record BudgetProposalsModel(IReadOnlyList<BudgetProposalItem> Items, BudgetProposalAddFormModel Add, string? Empty)
{
    /// <summary>The address of a year's proposals.</summary>
    public static string BaseUrl(int year) => $"{BudgetQuery.Path}/{year.ToString(CultureInfo.InvariantCulture)}/proposals";

    /// <summary>The address of one proposal.</summary>
    public static string Url(int year, Guid proposalId) => $"{BaseUrl(year)}/{proposalId}";

    /// <summary>The section for a year's proposals.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="proposals">The year's proposals.</param>
    /// <param name="emptyText">What the list says while there are no proposals.</param>
    public static BudgetProposalsModel For(int year, IReadOnlyList<ProposalDto> proposals, string emptyText) =>
        new(
            [.. proposals.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.Id)
                .Select(p => BudgetProposalItem.For(year, p))],
            BudgetProposalAddFormModel.For(year),
            proposals.Count == 0 ? emptyText : null);
}

/// <summary>
/// A proposal in the list.
/// </summary>
/// <param name="Id">The proposal's ID.</param>
/// <param name="Name">Its name.</param>
/// <param name="ChangeSummary">How many changes it holds, such as "2 changes".</param>
/// <param name="EditUrl">The address of its rename form.</param>
/// <param name="DropUrl">The address that drops it.</param>
/// <param name="EditLabel">The rename button's accessible name.</param>
/// <param name="DropLabel">The drop button's accessible name.</param>
/// <param name="DropConfirm">What the drop button asks before it drops the proposal.</param>
public sealed record BudgetProposalItem(
    Guid Id,
    string Name,
    string ChangeSummary,
    string EditUrl,
    string DropUrl,
    string EditLabel,
    string DropLabel,
    string DropConfirm)
{
    /// <summary>The list row for a proposal.</summary>
    public static BudgetProposalItem For(int year, ProposalDto proposal)
    {
        string url = BudgetProposalsModel.Url(year, proposal.Id);

        return new BudgetProposalItem(
            proposal.Id,
            proposal.Name,
            Summary(proposal.Changes?.Count ?? 0),
            $"{url}/edit",
            url,
            $"Rename {proposal.Name}",
            $"Drop {proposal.Name}",
            $"Drop {proposal.Name} and the changes in it? The plan stays as it is.");
    }

    private static string Summary(int count) => count switch
    {
        0 => "No changes yet",
        1 => "1 change",
        _ => $"{count.ToString(CultureInfo.InvariantCulture)} changes"
    };
}

/// <summary>
/// The form that creates a proposal: a name.
/// </summary>
/// <param name="Action">Where the form posts.</param>
/// <param name="Name">The name typed.</param>
/// <param name="Errors">What is wrong with the form.</param>
public sealed record BudgetProposalAddFormModel(string Action, string Name, FormErrors Errors)
{
    /// <summary>The form for a year, empty or with what was typed.</summary>
    public static BudgetProposalAddFormModel For(int year, string? name = null, FormErrors? errors = null) =>
        new(BudgetProposalsModel.BaseUrl(year), name ?? string.Empty, errors ?? FormErrors.None);
}

/// <summary>
/// The form that renames a proposal, in place of its row.
/// </summary>
/// <param name="Id">The proposal's ID.</param>
/// <param name="Action">Where the form sends the new name.</param>
/// <param name="CancelUrl">The address of the proposal's row, which cancelling restores.</param>
/// <param name="Name">The name.</param>
/// <param name="Errors">What is wrong with the form.</param>
public sealed record BudgetProposalEditFormModel(Guid Id, string Action, string CancelUrl, string Name, FormErrors Errors)
{
    /// <summary>The form for a proposal, filled with what was typed, or with the proposal's own name.</summary>
    public static BudgetProposalEditFormModel For(int year, ProposalDto proposal, string? name = null, FormErrors? errors = null)
    {
        string url = BudgetProposalsModel.Url(year, proposal.Id);

        return new BudgetProposalEditFormModel(proposal.Id, url, url, name ?? proposal.Name, errors ?? FormErrors.None);
    }
}
