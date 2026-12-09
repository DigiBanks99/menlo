using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Lib.Budget.Errors;
using ModelContextProtocol;

namespace Menlo.Api.Mcp;

/// <summary>
/// The add-by-name behaviour of the budget tools: an add whose name already exists in the same place returns the
/// existing record, so an import can be run again. The domain and the JSON endpoints still refuse a duplicate.
/// </summary>
public sealed class BudgetImport(
    BudgetHandlers budgets,
    BudgetLineHandlers lines,
    BeneficiaryTagHandlers tags)
{
    /// <summary>Whether two names are the same: trimmed, ignoring case.</summary>
    public static bool SameName(string? left, string? right) =>
        string.Equals(left?.Trim(), right?.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Finds a record, else adds it. When the add is refused as a duplicate (someone else added it in between), the
    /// record is read again and returned.
    /// </summary>
    public static async Task<AddResult> FindOrAddAsync(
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

        throw Refused(added.Error);
    }

    /// <summary>Turns a domain refusal into a tool error carrying its code and message.</summary>
    public static McpException Refused(BudgetError error) => new($"{error.Code}: {error.Message}");

    public async Task<IReadOnlyList<CategoryDto>> ListCategoriesAsync(int year, CancellationToken cancellationToken)
    {
        BudgetDto budget = await budgets.GetAsync(year, cancellationToken) ?? throw NoBudget(year);
        return budget.Categories;
    }

    public async Task<AddResult> AddCategoryAsync(int year, string? name, Guid? parentId, CancellationToken cancellationToken)
    {
        await ListCategoriesAsync(year, cancellationToken); // an unknown year is refused before anything is added

        return await FindOrAddAsync(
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
                Result<CategoryDto, BudgetError> added = await budgets.AddCategoryAsync(year, name, parentId, cancellationToken);
                return added.IsSuccess ? added.Value.Id : added.Error;
            },
            isDuplicate: error => error is CategoryNameTakenError);
    }

    public Task<AddResult> AddTagAsync(string? name, CancellationToken cancellationToken) =>
        FindOrAddAsync(
            find: async () => (await tags.ListAsync(cancellationToken)).FirstOrDefault(t => SameName(t.Name, name))?.Id,
            add: async () =>
            {
                Result<BeneficiaryTagDto, BudgetError> created = await tags.CreateAsync(name, cancellationToken);
                return created.IsSuccess ? created.Value.Id : created.Error;
            },
            isDuplicate: error => error is BeneficiaryTagNameTakenError);

    public async Task<AddResult> AddLineAsync(int year, AddLineRequest request, CancellationToken cancellationToken)
    {
        if (await budgets.GetAsync(year, cancellationToken) is null)
        {
            throw NoBudget(year);
        }

        // Lines have no duplicate refusal in the domain, so there is no race path to re-read for
        return await FindOrAddAsync(
            find: async () => (await lines.FindLineByNameAsync(year, request.CategoryId, request.Name, cancellationToken))?.Id,
            add: async () =>
            {
                Result<LineDto, BudgetError> added = await lines.AddLineAsync(year, request, cancellationToken);
                return added.IsSuccess ? added.Value.Id : added.Error;
            },
            isDuplicate: _ => false);
    }

    private static McpException NoBudget(int year) =>
        new($"{new BudgetNotFoundError(year).Code}: {year} has no budget. Create the budget in Menlo first.");
}

/// <summary>The ID of the record an add returned, and whether it was made now or already there.</summary>
public sealed record AddResult(Guid Id, bool Created);
