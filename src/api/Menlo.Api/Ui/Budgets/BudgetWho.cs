using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The members and beneficiary tags the "Who it is for" filter offers.
/// </summary>
/// <param name="Members">The members who have signed in.</param>
/// <param name="Tags">The beneficiary tags.</param>
public sealed record BudgetWhoChoices(IReadOnlyList<MemberDto> Members, IReadOnlyList<BeneficiaryTagDto> Tags)
{
    /// <summary>No choices beyond "Everyone" and "Household".</summary>
    public static BudgetWhoChoices None { get; } = new([], []);
}

/// <summary>
/// One choice of the "Who it is for" filter.
/// </summary>
/// <param name="Name">What it is called.</param>
/// <param name="Url">The address of the page with this filter.</param>
/// <param name="IsSelected">Whether it is the filter the page has.</param>
/// <param name="Rename">The button that renames it, for a beneficiary tag; null for the others.</param>
public sealed record BudgetWhoChoice(string Name, string Url, bool IsSelected, BudgetTagRename? Rename = null)
{
    /// <summary>The choice for a beneficiary tag, which can be renamed.</summary>
    /// <param name="query">The page's state: the choice keeps it, and changes the filter.</param>
    /// <param name="tag">The tag.</param>
    public static BudgetWhoChoice ForTag(BudgetQuery query, BeneficiaryTagDto tag) =>
        For(query, tag.Name, BudgetWhoModel.Tag(tag.Id)) with
        {
            Rename = new BudgetTagRename(BudgetTagEditFormModel.Url(query, tag.Id, "/edit"), $"Rename {tag.Name}")
        };

    /// <summary>The choice for a filter value.</summary>
    /// <param name="query">The page's state: the choice keeps it, and changes the filter.</param>
    /// <param name="name">What it is called.</param>
    /// <param name="value">The filter's value, or null for every line.</param>
    public static BudgetWhoChoice For(BudgetQuery query, string name, string? value) =>
        new(name, (query with { Who = value }).Url(), value == query.Who);

    /// <summary>The value of the choice's aria-current.</summary>
    public string? AriaCurrent => IsSelected ? "true" : null;
}

/// <summary>
/// The button that swaps a tag's row for its rename form.
/// </summary>
/// <param name="EditUrl">The address of the form.</param>
/// <param name="Label">The button's accessible name.</param>
public sealed record BudgetTagRename(string EditUrl, string Label);

/// <summary>
/// The form that renames a beneficiary tag, in place of its row. Its addresses carry the page's state, because the row is
/// also the link that filters the grid and has to keep it.
/// </summary>
/// <param name="Id">The tag's ID.</param>
/// <param name="Action">Where the form sends the new name.</param>
/// <param name="CancelUrl">The address of the tag's row, which cancelling restores.</param>
/// <param name="Name">The name typed, or the tag's own.</param>
/// <param name="Errors">What is wrong with the form.</param>
public sealed record BudgetTagEditFormModel(Guid Id, string Action, string CancelUrl, string Name, FormErrors Errors)
{
    /// <summary>The form for a tag, with what was typed and what was wrong with it.</summary>
    public static BudgetTagEditFormModel For(BudgetQuery query, BeneficiaryTagDto tag, string? name = null, FormErrors? errors = null)
    {
        string url = Url(query, tag.Id);

        return new BudgetTagEditFormModel(tag.Id, url, url, name ?? tag.Name, errors ?? FormErrors.None);
    }

    /// <summary>The address of a tag, or of something under it, with the page's state.</summary>
    /// <param name="query">The page's state.</param>
    /// <param name="tagId">The tag's ID.</param>
    /// <param name="under">What comes after the tag in the path, such as "/edit".</param>
    public static string Url(BudgetQuery query, Guid tagId, string under = "") =>
        $"{BudgetQuery.Path}/beneficiary-tags/{tagId}{under}{query.Url()[BudgetQuery.Path.Length..]}";
}

/// <summary>
/// The note above the grid while a "Who it is for" filter is set.
/// </summary>
/// <param name="Label">Who the grid is limited to, such as "Child A".</param>
/// <param name="ClearUrl">The address of the page with no filter.</param>
public sealed record BudgetWhoNoticeModel(string Label, string ClearUrl);

/// <summary>
/// What the "Who it is for" section of the side rail shows: every line, the household's, each member's and each tag's.
/// </summary>
/// <param name="Choices">The choices, in order.</param>
/// <param name="Notice">The note above the grid for the filter that is set; null while none is.</param>
public sealed record BudgetWhoModel(IReadOnlyList<BudgetWhoChoice> Choices, BudgetWhoNoticeModel? Notice)
{
    /// <summary>The filter's value for the household's lines.</summary>
    public const string Household = "household";

    /// <summary>The filter's value for a member's lines.</summary>
    public static string Member(Guid id) => $"member:{id}";

    /// <summary>The filter's value for a tag's lines.</summary>
    public static string Tag(Guid id) => $"tag:{id}";

    /// <summary>The section for a page state.</summary>
    /// <param name="query">The page's state: each choice keeps it, and changes the filter.</param>
    /// <param name="choices">The members and tags to offer.</param>
    public static BudgetWhoModel For(BudgetQuery query, BudgetWhoChoices choices)
    {
        BudgetWhoChoice[] list =
        [
            BudgetWhoChoice.For(query, "Everyone", null),
            BudgetWhoChoice.For(query, "Household", Household),
            .. choices.Members.Select(member => BudgetWhoChoice.For(query, member.DisplayName, Member(member.Id))),
            .. choices.Tags.Select(tag => BudgetWhoChoice.ForTag(query, tag))
        ];

        // A filter that names someone no longer offered still limits the grid, so the note says so
        string? label = query.Who is null ? null : Array.Find(list, choice => choice.IsSelected)?.Name ?? "Someone who is no longer listed";

        return new BudgetWhoModel(list, label is null ? null : new BudgetWhoNoticeModel(label, (query with { Who = null }).Url()));
    }
}

/// <summary>
/// The "Who it is for" filter's reading of the query, and how it limits the grid's lines.
/// </summary>
internal static class BudgetWhoFilter
{
    /// <summary>The filter a query value names, spelled one way, or null for anything that is not one.</summary>
    public static string? Normalise(string? who) => who switch
    {
        BudgetWhoModel.Household => who,
        _ when who is not null && who.StartsWith("member:", StringComparison.Ordinal) && Guid.TryParse(who["member:".Length..], out Guid member) => BudgetWhoModel.Member(member),
        _ when who is not null && who.StartsWith("tag:", StringComparison.Ordinal) && Guid.TryParse(who["tag:".Length..], out Guid tag) => BudgetWhoModel.Tag(tag),
        _ => null
    };

    /// <summary>Whether a line with this beneficiary is one the filter lets through.</summary>
    public static bool Matches(string who, BeneficiaryDto beneficiary) => who == BudgetWhoModel.Household
        ? beneficiary.Household
        : beneficiary.MemberId is { } member
            ? who == BudgetWhoModel.Member(member)
            : beneficiary.TagId is { } tag && who == BudgetWhoModel.Tag(tag);

    /// <summary>
    /// The rows with only the lines, and the payslips (by their net pay), the filter lets through. A line whose beneficiary isn't known, such as one a
    /// proposal stages, is left out while a filter is set.
    /// </summary>
    /// <param name="rows">The grid's rows.</param>
    /// <param name="who">The filter, or null for every line.</param>
    /// <param name="beneficiaries">Who each line is for, by line ID.</param>
    public static IReadOnlyList<BudgetCategoryRow> Apply(
        IReadOnlyList<BudgetCategoryRow> rows,
        string? who,
        IReadOnlyDictionary<Guid, BeneficiaryDto>? beneficiaries) => who is null
        ? rows
        : [.. rows.Select(row => row with
        {
            Lines = [.. row.Lines.Where(line => beneficiaries is not null && beneficiaries.TryGetValue(line.Id, out BeneficiaryDto? beneficiary) && Matches(who, beneficiary))],
            Payslips = [.. row.PayslipRows.Where(payslip => beneficiaries is not null && beneficiaries.TryGetValue(payslip.NetPayLineId, out BeneficiaryDto? beneficiary) && Matches(who, beneficiary))]
        })];
}
