using System.Text.Json.Serialization;

namespace Menlo.Api.Budget;

/// <summary>
/// The body of <c>POST /api/budgets</c>: the calendar year to create a budget for.
/// </summary>
/// <param name="Year">The calendar year the budget covers.</param>
public sealed record CreateBudgetRequest(int Year);

/// <summary>
/// The body of <c>POST /api/budgets/{year}/categories</c>: the new category's name, and the top-level category it sits
/// under, if any.
/// </summary>
/// <param name="Name">The category's name.</param>
/// <param name="ParentId">The ID of the top-level category it sits under, or <see langword="null"/> for a top-level
/// category.</param>
public sealed record AddCategoryRequest(string? Name, Guid? ParentId = null);

/// <summary>
/// The body of <c>PATCH /api/budgets/{year}/categories/{id}</c>: a new name, a new place, or both. A property that
/// is left out is left as it is. A <c>parentId</c> that is <c>null</c> moves the category to the top level.
/// </summary>
public sealed class UpdateCategoryRequest
{
    private Guid? _parentId;

    /// <summary>The category's new name, or <see langword="null"/> to keep it.</summary>
    public string? Name { get; init; }

    /// <summary>The ID of the top-level category to move it under, or <see langword="null"/> for the top level.</summary>
    public Guid? ParentId
    {
        get => _parentId;
        init
        {
            _parentId = value;
            HasParentId = true;
        }
    }

    /// <summary>Whether the body has a <c>parentId</c>, even a <c>null</c> one, so the category is to be moved.</summary>
    [JsonIgnore]
    public bool HasParentId { get; private set; }
}

/// <summary>
/// A budget: the household's plan for one calendar year.
/// </summary>
/// <param name="Id">The budget's ID.</param>
/// <param name="Year">The calendar year it covers.</param>
/// <param name="Categories">Its top-level categories, by name, each with its subcategories.</param>
public sealed record BudgetDto(Guid Id, int Year, IReadOnlyList<CategoryDto> Categories);

/// <summary>
/// A budget's category.
/// </summary>
/// <param name="Id">The category's ID.</param>
/// <param name="Name">Its name.</param>
/// <param name="ParentId">The ID of the top-level category it sits under, or <see langword="null"/> when it is
/// top-level.</param>
/// <param name="Children">Its subcategories, by name. A subcategory has none.</param>
public sealed record CategoryDto(Guid Id, string Name, Guid? ParentId, IReadOnlyList<CategoryDto> Children);

/// <summary>
/// The body of <c>POST /api/budgets/{year}/copy</c>: the checklist's answers. The body can be left out, and so can any
/// trigger in it: the budget's own record of the trigger stands.
/// </summary>
/// <param name="Triggers">Which triggers have happened. One that has is folded into next year's baseline; one that
/// hasn't carries into next year, in January when its month has passed.</param>
/// <param name="EventLines">Which event lines to keep. One left out is kept.</param>
/// <param name="DismissZeroLines">Whether to dismiss the lines planned at R0 in every month of this year. Left out, they
/// carry.</param>
public sealed record CopyBudgetRequest(
    IReadOnlyList<CopyTriggerChoiceDto>? Triggers,
    IReadOnlyList<CopyEventLineChoiceDto>? EventLines = null,
    bool DismissZeroLines = false);

/// <summary>
/// One event line's answer on the checklist.
/// </summary>
/// <param name="Id">The event line's ID.</param>
/// <param name="Keep">Whether next year keeps it.</param>
public sealed record CopyEventLineChoiceDto(Guid Id, bool Keep);

/// <summary>
/// A line the checklist asks about.
/// </summary>
/// <param name="Id">The line's ID.</param>
/// <param name="Name">Its name.</param>
/// <param name="CategoryName">The name of the category it sits in.</param>
public sealed record CopyChecklistLineDto(Guid Id, string Name, string CategoryName);

/// <summary>
/// One trigger's answer on the checklist.
/// </summary>
/// <param name="Id">The trigger's ID.</param>
/// <param name="Realized">Whether it has happened.</param>
public sealed record CopyTriggerChoiceDto(Guid Id, bool Realized);

/// <summary>
/// What a year copy asks about, from <c>GET /api/budgets/{year}/copy-checklist</c>.
/// </summary>
/// <param name="Triggers">The year's triggers, earliest month first, each with whether it has happened.</param>
/// <param name="EventLines">The year's event lines, to keep or dismiss, by name.</param>
/// <param name="ZeroLines">The lines planned at R0 in every month of the year, to dismiss or keep, by name. An event line
/// isn't one.</param>
public sealed record CopyChecklistDto(
    IReadOnlyList<TriggerDto> Triggers,
    IReadOnlyList<CopyChecklistLineDto> EventLines,
    IReadOnlyList<CopyChecklistLineDto> ZeroLines);

/// <summary>
/// What deleting a year's budget takes with it, for the page to show before anyone confirms.
/// </summary>
/// <param name="Year">The calendar year.</param>
/// <param name="Categories">How many categories it has, subcategories included.</param>
/// <param name="Lines">How many lines it has, each payslip's net pay included.</param>
/// <param name="Payslips">How many payslips it has.</param>
/// <param name="Triggers">How many triggers it has.</param>
/// <param name="Proposals">How many proposals it has.</param>
/// <param name="Refusal">Why it can't be deleted, or <see langword="null"/> when it can.</param>
public sealed record BudgetDeletionDto(
    int Year,
    int Categories,
    int Lines,
    int Payslips,
    int Triggers,
    int Proposals,
    string? Refusal);
