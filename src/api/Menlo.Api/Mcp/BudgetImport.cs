using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Application.Budget;
using Menlo.Lib.Budget.Errors;
using ModelContextProtocol;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Mcp;

/// <summary>
/// The add-by-name behaviour of the budget tools: an add whose name already exists in the same place returns the
/// existing record, so an import can be run again. The domain and the JSON endpoints still refuse a duplicate.
/// </summary>
public sealed class BudgetImport(
    BudgetHandlers budgets,
    BudgetLineHandlers lines,
    BeneficiaryTagHandlers tags,
    RentalUnitHandlers rentalUnits)
{
    /// <summary>Whether two names are the same: trimmed, ignoring case.</summary>
    public static bool SameName(string? left, string? right) =>
        string.Equals(left?.Trim(), right?.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Finds a record, else adds it. When the add is refused as a duplicate (someone else added it in between), the
    /// record is read again and returned.
    /// </summary>
    public static async Task<Result<AddResult, BudgetError>> FindOrAddAsync(
        Func<Task<Guid?>> find,
        Func<Task<Result<Guid, BudgetError>>> add,
        Func<BudgetError, bool> isDuplicate)
    {
        if (await find() is { } existing)
        {
            return new AddResult(existing, Created: false);
        }

        Result<Guid, BudgetError> added = await add();
        if (added.IsSuccess)
        {
            return new AddResult(added.Value, Created: true);
        }

        if (isDuplicate(added.Error) && await find() is { } raced)
        {
            return new AddResult(raced, Created: false);
        }

        return added.Error;
    }

    /// <summary>The words of the refusal for a version that isn't the budget's current one, or isn't there.</summary>
    public const string StaleVersion = "The budget changed since you read it. Call get_budget again.";

    /// <summary>The refusal for a change made with a stale or missing version. Nothing was changed.</summary>
    public static McpException StaleVersionRefused() => new($"{new BudgetChangedError().Code}: {StaleVersion} Nothing was saved.");

    /// <summary>
    /// Loads a year's budget for a change, once the version the caller read turns out to be the budget's current one.
    /// </summary>
    /// <param name="context">The budgets.</param>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="version">The budget's version the caller read.</param>
    /// <param name="cancellationToken">A token to cancel the call.</param>
    /// <returns>The budget.</returns>
    /// <exception cref="McpException">The year has no budget, or the version is missing or isn't the current one.</exception>
    public static async Task<BudgetAggregate> LoadToChangeAsync(IBudgetContext context, int year, string? version, CancellationToken cancellationToken)
    {
        BudgetAggregate budget = await context.LoadBudgetAsync(year, cancellationToken) ?? throw NoBudget(year);

        return !string.IsNullOrWhiteSpace(version) && string.Equals(context.VersionOf(budget), version.Trim(), StringComparison.OrdinalIgnoreCase)
            ? budget
            : throw StaleVersionRefused();
    }

    public async Task<IReadOnlyList<CategoryDto>> ListCategoriesAsync(int year, CancellationToken cancellationToken)
    {
        BudgetDto budget = await budgets.GetAsync(year, cancellationToken) ?? throw NoBudget(year);
        return budget.Categories;
    }

    /// <summary>
    /// Adds a category, or finds the sibling of that name, in the loaded budget without saving: the list the call is
    /// part of saves once.
    /// </summary>
    public Task<Result<AddResult, BudgetError>> AddCategoryAsync(int year, string? name, Guid? parentId, CancellationToken cancellationToken) =>
        FindOrAddAsync(
            find: async () =>
            {
                IReadOnlyList<CategoryDto> current = await ListCategoriesAsync(year, cancellationToken);
                IEnumerable<CategoryDto> siblings = parentId is { } parent
                    ? current.Where(c => c.Id == parent).SelectMany(c => c.Children)
                    : current;
                return siblings.FirstOrDefault(c => SameName(c.Name, name))?.Id;
            },
            add: async () =>
            {
                Result<CategoryDto, BudgetError> added = await budgets.AddCategoryAsync(year, name, parentId, cancellationToken, save: false);
                return added.IsSuccess ? added.Value.Id : added.Error;
            },
            isDuplicate: error => error is CategoryNameTakenError);

    /// <summary>Adds a beneficiary tag, or finds the one of that name, without saving.</summary>
    public Task<Result<AddResult, BudgetError>> AddTagAsync(string? name, CancellationToken cancellationToken) =>
        FindOrAddAsync(
            find: async () => (await tags.ListAsync(cancellationToken)).FirstOrDefault(t => SameName(t.Name, name))?.Id
                ?? tags.FindPending(name),
            add: async () =>
            {
                Result<BeneficiaryTagDto, BudgetError> created = await tags.CreateAsync(name, cancellationToken, save: false);
                return created.IsSuccess ? created.Value.Id : created.Error;
            },
            isDuplicate: error => error is BeneficiaryTagNameTakenError);

    /// <summary>Adds a rental unit, or finds the one of that name, without saving.</summary>
    public Task<Result<AddResult, BudgetError>> AddRentalUnitAsync(string? name, CancellationToken cancellationToken) =>
        FindOrAddAsync(
            find: async () => (await rentalUnits.ListAsync(cancellationToken)).FirstOrDefault(u => SameName(u.Name, name))?.Id
                ?? rentalUnits.FindPending(name),
            add: async () =>
            {
                Result<RentalUnitDto, BudgetError> created = await rentalUnits.CreateAsync(name, cancellationToken, save: false);
                return created.IsSuccess ? created.Value.Id : created.Error;
            },
            isDuplicate: error => error is RentalUnitNameTakenError);

    /// <summary>Adds a line, or finds the one of that name in its category, without saving.</summary>
    public Task<Result<AddResult, BudgetError>> AddLineAsync(int year, AddLineRequest request, CancellationToken cancellationToken) =>
        // Lines have no duplicate refusal in the domain, so there is no race path to re-read for
        FindOrAddAsync(
            find: async () => (await lines.FindLineByNameAsync(year, request.CategoryId, request.Name, cancellationToken))?.Id,
            add: async () =>
            {
                Result<LineDto, BudgetError> added = await lines.AddLineAsync(year, request, cancellationToken, save: false);
                return added.IsSuccess ? added.Value.Id : added.Error;
            },
            isDuplicate: _ => false);

    public static McpException NoBudget(int year) =>
        new($"{new BudgetNotFoundError(year).Code}: {year} has no budget. Create the budget in Menlo first.");
}

/// <summary>The ID of the record an add returned, and whether it was made now or already there.</summary>
public sealed record AddResult(Guid Id, bool Created);
