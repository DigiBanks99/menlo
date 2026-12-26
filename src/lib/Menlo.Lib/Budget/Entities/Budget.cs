using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Enums;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// Aggregate root for a household's budget: its committed statement, for one calendar year (January to December), of
/// what it expects to earn and spend. There is one budget per year, and it has no draft state: a budget is planned
/// from the moment it's made.
/// </summary>
public sealed partial class Budget : IAggregateRoot<BudgetId>, IHasDomainEvents, IAuditable
{
    /// <summary>The earliest year a budget can cover.</summary>
    public const int MinYear = 1;

    /// <summary>The latest year a budget can cover.</summary>
    public const int MaxYear = 9999;

    private readonly List<IDomainEvent> _domainEvents = [];
    private readonly List<Category> _categories = [];

    /// <summary>
    /// Private constructor for EF Core hydration.
    /// </summary>
    private Budget(
        BudgetId id,
        int year)
    {
        Id = id;
        Year = year;
    }

    /// <summary>
    /// Gets the unique identifier for this budget.
    /// </summary>
    public BudgetId Id { get; }

    /// <summary>
    /// Gets the calendar year this budget covers.
    /// </summary>
    public int Year { get; }

    /// <summary>
    /// Gets the budget's categories, top-level ones and their subcategories alike. A subcategory's
    /// <see cref="Category.ParentId"/> names the top-level category it sits under.
    /// </summary>
    public IReadOnlyCollection<Category> Categories => _categories.AsReadOnly();

    private AuditInfo _audit;

    /// <summary>
    /// Who created and last modified this, and when. The <see cref="IAuditable"/> members read from it.
    /// </summary>
    public AuditInfo AuditInfo => _audit;

    /// <inheritdoc />
    public UserId? CreatedBy => _audit.CreatedBy;

    /// <inheritdoc />
    public DateTimeOffset? CreatedAt => _audit.CreatedAt;

    /// <inheritdoc />
    public UserId? ModifiedBy => _audit.ModifiedBy;

    /// <inheritdoc />
    public DateTimeOffset? ModifiedAt => _audit.ModifiedAt;

    /// <inheritdoc />
    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    /// <summary>
    /// Creates the budget for a calendar year. Whether the year already has one is checked where budgets are stored,
    /// since one budget can't see the others.
    /// </summary>
    /// <param name="year">The calendar year the budget covers.</param>
    /// <returns>The new budget, or why it can't be created.</returns>
    public static Result<Budget, BudgetError> Create(int year)
    {
        if (year is < MinYear or > MaxYear)
        {
            return new InvalidBudgetYearError(year);
        }

        Budget budget = new(
            id: BudgetId.NewId(),
            year: year);

        budget.AddDomainEvent(new BudgetCreatedEvent(budget.Id, year));

        return budget;
    }

    /// <summary>
    /// Deletes the budget as a whole, with its categories, lines and everything on them, payslips, triggers,
    /// proposals and what it remembers of dismissed suggestions. Beneficiary tags and rental units belong to the
    /// household and stay. A budget with a payment can't be deleted, nor one whose year has started, since its frozen
    /// months were planned and must stay. Payments live outside the budget, so the caller says whether any line has one.
    /// The caller removes the budget from where it is stored when this succeeds.
    /// </summary>
    /// <param name="hasPayments">Whether any of the budget's lines has a payment.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>Nothing when the budget may be deleted, or why not: it has payments, or its year has started.</returns>
    public UnitResult<BudgetError> Delete(bool hasPayments, DateOnly currentMonth)
    {
        UnitResult<BudgetError> allowed = CheckDelete(hasPayments, currentMonth);
        if (allowed.IsFailure)
        {
            return allowed;
        }

        AddDomainEvent(new BudgetDeletedEvent(Id, Year));

        return allowed;
    }

    /// <summary>
    /// Checks whether <see cref="Delete"/> would delete the budget, and changes nothing. For showing why it can't before
    /// anyone tries.
    /// </summary>
    /// <param name="hasPayments">Whether any of the budget's lines has a payment.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <returns>Nothing when the budget may be deleted, or why not: it has payments, or its year has started.</returns>
    public UnitResult<BudgetError> CheckDelete(bool hasPayments, DateOnly currentMonth)
    {
        if (hasPayments)
        {
            return new BudgetHasPaymentsError(Year);
        }

        // A month is frozen once it is before the current month, so the year has started when January is
        if (BudgetCalendar.StateOf(Year, 1, currentMonth) == BudgetMonthState.Frozen)
        {
            return new BudgetYearStartedError(Year);
        }

        return UnitResult.Success<BudgetError>();
    }

    /// <summary>
    /// Adds a category to the budget: a top-level one, or a subcategory under a top-level one. Categories nest at most
    /// two deep, and a category's name is unique among its siblings, ignoring case.
    /// </summary>
    /// <param name="name">The category's name. Spaces around it are trimmed.</param>
    /// <param name="parentId">The top-level category it sits under, or <see langword="null"/> for a top-level one.</param>
    /// <returns>The new category, or why it can't be added: its name is blank, too long or taken among its siblings,
    /// or its parent isn't in the budget, is itself a subcategory or has lines.</returns>
    public Result<Category, BudgetError> AddCategory(string? name, CategoryId? parentId)
    {
        if (!TextRule.TryTrim(name, Category.MaxNameLength, out string? trimmed))
        {
            return new InvalidCategoryNameError(name);
        }

        if (parentId is { } id)
        {
            Category? parent = _categories.Find(category => category.Id == id);
            if (parent is null)
            {
                return new CategoryNotFoundError(id);
            }

            if (!parent.IsTopLevel)
            {
                return new CategoryTooDeepError(id);
            }

            if (_lines.Exists(line => line.CategoryId == id))
            {
                return new CategoryHasLinesError(id);
            }
        }

        if (_categories.Exists(category =>
                category.ParentId == parentId && string.Equals(category.Name, trimmed, StringComparison.OrdinalIgnoreCase)))
        {
            return new CategoryNameTakenError(trimmed);
        }

        Category added = Category.Create(Id, trimmed, parentId);
        _categories.Add(added);
        AddDomainEvent(new CategoryAddedEvent(Id, added.Id, added.Name, parentId));

        return added;
    }

    /// <summary>
    /// Renames a category, moves it, or both. The category keeps its ID. Nothing changes unless every change is
    /// allowed. The name follows the rules of <see cref="AddCategory"/>, and so does the place: under a top-level
    /// category, or at the top level. A category that has subcategories can't be moved under another one.
    /// </summary>
    /// <param name="categoryId">The category to change.</param>
    /// <param name="name">The new name, or <see langword="null"/> to keep the name.</param>
    /// <param name="move">Whether to move the category. When <see langword="false"/>, <paramref name="parentId"/> is
    /// ignored.</param>
    /// <param name="parentId">The top-level category to move it under, or <see langword="null"/> to make it top-level.</param>
    /// <returns>The changed category, or why it can't change: it isn't in the budget, the name is blank, too long or
    /// taken among the siblings it will have, the new parent isn't in the budget, is a subcategory or is the category
    /// itself or has lines, or the category has subcategories and the new parent isn't the top level.</returns>
    public Result<Category, BudgetError> UpdateCategory(CategoryId categoryId, string? name, bool move, CategoryId? parentId)
    {
        Category? category = _categories.Find(c => c.Id == categoryId);
        if (category is null)
        {
            return new CategoryNotFoundError(categoryId);
        }

        string? trimmed = null;
        if (name is not null && !TextRule.TryTrim(name, Category.MaxNameLength, out trimmed))
        {
            return new InvalidCategoryNameError(name);
        }

        CategoryId? newParentId = move ? parentId : category.ParentId;
        if (move && parentId is { } id)
        {
            if (id == categoryId)
            {
                return new CategoryOwnParentError(categoryId);
            }

            Category? parent = _categories.Find(c => c.Id == id);
            if (parent is null)
            {
                return new CategoryNotFoundError(id);
            }

            if (!parent.IsTopLevel)
            {
                return new CategoryTooDeepError(id);
            }

            if (!IsLowestLevel(categoryId))
            {
                return new CategoryHasChildrenError(categoryId);
            }

            if (_lines.Exists(line => line.CategoryId == id))
            {
                return new CategoryHasLinesError(id);
            }
        }

        string newName = trimmed ?? category.Name;
        if (_categories.Exists(c =>
                c.Id != categoryId && c.ParentId == newParentId && string.Equals(c.Name, newName, StringComparison.OrdinalIgnoreCase)))
        {
            return new CategoryNameTakenError(newName);
        }

        if (newName != category.Name)
        {
            category.Rename(newName);
            AddDomainEvent(new CategoryRenamedEvent(Id, categoryId, newName));
        }

        if (newParentId != category.ParentId)
        {
            category.MoveUnder(newParentId);
            AddDomainEvent(new CategoryMovedEvent(Id, categoryId, newParentId));
        }

        return category;
    }

    /// <summary>
    /// Removes a category from the budget, for good. Only an empty category can go: that means one without
    /// subcategories or lines, and with no unsorted splits on it. Payments live outside the budget, so the caller
    /// says whether any unsorted split is on the category.
    /// </summary>
    /// <param name="categoryId">The category to remove.</param>
    /// <param name="hasUnsortedSplits">Whether any payment of this budget has an unsorted split on the category.</param>
    /// <returns>Nothing on success, or why it can't be removed: the budget has no such category, the category isn't
    /// empty, or it holds unsorted splits.</returns>
    public UnitResult<BudgetError> RemoveCategory(CategoryId categoryId, bool hasUnsortedSplits)
    {
        Category? category = _categories.Find(c => c.Id == categoryId);
        if (category is null)
        {
            return new CategoryNotFoundError(categoryId);
        }

        if (!IsEmpty(category))
        {
            return new CategoryNotEmptyError(categoryId);
        }

        if (hasUnsortedSplits)
        {
            return new CategoryHasUnsortedSplitsError(categoryId);
        }

        _categories.Remove(category);
        AddDomainEvent(new CategoryRemovedEvent(Id, categoryId));

        return UnitResult.Success<BudgetError>();
    }

    /// <summary>Finds a category of this budget.</summary>
    /// <param name="categoryId">The category to find.</param>
    /// <returns>The category, or <see langword="null"/> when the budget has no such category.</returns>
    public Category? FindCategory(CategoryId categoryId) => _categories.Find(c => c.Id == categoryId);

    /// <summary>Says whether a category has no subcategories: the only kind that takes lines and payments.</summary>
    /// <param name="categoryId">The category to check.</param>
    /// <returns><see langword="true"/> when no category has it as its parent.</returns>
    public bool IsLowestLevel(CategoryId categoryId) => !_categories.Exists(c => c.ParentId == categoryId);

    // Whether a category holds nothing the budget itself knows of. Unsorted splits are payments', so the caller says.
    private bool IsEmpty(Category category) =>
        IsLowestLevel(category.Id)
        && !_lines.Exists(line => line.CategoryId == category.Id)
        && !_proposals.Exists(proposal => proposal.Changes.Any(change => change.CategoryId == category.Id));

    /// <inheritdoc />
    public void AddDomainEvent<TEvent>(TEvent domainEvent) where TEvent : IDomainEvent
    {
        _domainEvents.Add(domainEvent);
    }

    /// <inheritdoc />
    public void ClearDomainEvents()
    {
        _domainEvents.Clear();
    }

    /// <inheritdoc />
    public void Audit(IAuditStampFactory factory, AuditOperation operation) =>
        _audit = _audit.Apply(factory.CreateStamp(), operation);
}
