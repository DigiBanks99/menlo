using Menlo.Api.Budget;
using Menlo.Lib.Budget.Entities;
using ModelContextProtocol.Server;
using System.ComponentModel;

namespace Menlo.Api.Mcp;

/// <summary>The budget tools Claude can call, as the member who signed in.</summary>
[McpServerToolType]
public sealed class BudgetTools
{
    [McpServerTool(Name = "list_categories", ReadOnly = true)]
    [Description("Lists a year's budget categories as a tree (two levels): each has an id, name, parentId (null at the root) and children. Call it before adding categories or lines to get IDs. Fails if the year has no budget: the budget must be created in Menlo first.")]
    public static async Task<IReadOnlyList<CategoryDto>> ListCategories(
        BudgetImport import,
        [Description("The calendar year, e.g. 2027.")] int year,
        CancellationToken cancellationToken) =>
        await import.ListCategoriesAsync(year, cancellationToken);

    [McpServerTool(Name = "list_members", ReadOnly = true)]
    [Description("Lists the household members who have signed in to Menlo: userId and displayName. Only these can be payers or member beneficiaries of a line. Call it before add_line.")]
    public static async Task<IReadOnlyList<MemberItem>> ListMembers(MemberHandlers members, CancellationToken cancellationToken) =>
        [.. (await members.ListAsync(cancellationToken)).Select(m => new MemberItem(m.Id, m.DisplayName))];

    [McpServerTool(Name = "list_beneficiary_tags", ReadOnly = true)]
    [Description("Lists the beneficiary tags (id and name): named stand-ins for people who don't sign in to Menlo, such as a child. Call it before add_line to get tag IDs.")]
    public static async Task<IReadOnlyList<BeneficiaryTagDto>> ListBeneficiaryTags(BeneficiaryTagHandlers tags, CancellationToken cancellationToken) =>
        await tags.ListAsync(cancellationToken);

    [McpServerTool(Name = "add_category", ReadOnly = false, Idempotent = true, Destructive = false)]
    [Description("Adds a budget category to a year: at the root, or under a root category by passing its parentId (from list_categories). Only two levels exist. If a sibling with the same name (ignoring case and surrounding spaces) already exists, nothing is added and its id is returned with created=false, so an import can be run again.")]
    public static async Task<AddResult> AddCategory(
        BudgetImport import,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The category's name.")] string name,
        [Description("The id of the root category to add it under. Leave out for a root category.")] Guid? parentId = null,
        CancellationToken cancellationToken = default) =>
        await import.AddCategoryAsync(year, name, parentId, cancellationToken);

    [McpServerTool(Name = "add_beneficiary_tag", ReadOnly = false, Idempotent = true, Destructive = false)]
    [Description("Adds a beneficiary tag: how to record a person who doesn't sign in to Menlo. If a tag with that name already exists (ignoring case), its id is returned with created=false.")]
    public static async Task<AddResult> AddBeneficiaryTag(
        BudgetImport import,
        [Description("The tag's name.")] string name,
        CancellationToken cancellationToken) =>
        await import.AddTagAsync(name, cancellationToken);

    [McpServerTool(Name = "add_line", ReadOnly = false, Idempotent = true, Destructive = false)]
    [Description("Adds a budget line to a lowest-level category (one with no children) of a year. direction is 'income' or 'expense'; lineType is 'fixed', 'variable', 'provision' or 'event'. payers are members (userId from list_members) with whole-number percents that add up to 100. beneficiary is exactly one of { memberId }, { tagId } or { household: true }. canBeCut says whether the line may be suggested for cutting. If a line with the same name already exists in the category, it is returned as is (its other fields are not changed) with created=false. Amounts are not set here.")]
    public static async Task<AddResult> AddLine(
        BudgetImport import,
        [Description("The calendar year, e.g. 2027.")] int year,
        [Description("The id of the lowest-level category, from list_categories.")] Guid categoryId,
        [Description("The line's name.")] string name,
        [Description("'income' or 'expense'.")] LineDirection direction,
        [Description("'fixed', 'variable', 'provision' or 'event'.")] LineType lineType,
        [Description("Who pays, with percents adding to 100.")] IReadOnlyList<PayerDto> payers,
        [Description("Who the line is for: { memberId } or { tagId } or { household: true }.")] BeneficiaryDto beneficiary,
        [Description("Whether the line may be suggested for cutting.")] bool canBeCut,
        CancellationToken cancellationToken) =>
        await import.AddLineAsync(
            year,
            new AddLineRequest(categoryId, name, direction, lineType, payers, beneficiary, canBeCut),
            cancellationToken);
}

/// <summary>A member who can pay for a line.</summary>
public sealed record MemberItem(Guid UserId, string DisplayName);
