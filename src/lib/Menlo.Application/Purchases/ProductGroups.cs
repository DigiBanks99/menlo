using CSharpFunctionalExtensions;
using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.Errors;
using Menlo.Lib.Purchases.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Menlo.Application.Purchases;

/// <summary>
/// A group that was asked for.
/// </summary>
/// <param name="Id">The group.</param>
/// <param name="Name">Its name.</param>
/// <param name="Added">Whether it was added now. Otherwise it was there already.</param>
public sealed record AskedGroup(ProductGroupId Id, string Name, bool Added);

/// <summary>
/// Two groups that were joined.
/// </summary>
/// <param name="Gone">The name of the one that is gone.</param>
/// <param name="Stays">The name of the one that has all the products now.</param>
/// <param name="Products">How many products went along.</param>
public sealed record JoinedGroups(string Gone, string Stays, int Products);

/// <summary>
/// Adds, renames and joins the groups products are in.
/// </summary>
/// <param name="context">Where the groups are.</param>
public sealed class ProductGroups(IPurchaseContext context)
{
    /// <summary>
    /// Adds the groups that aren't there yet, all of them or none.
    /// </summary>
    /// <param name="names">Their names.</param>
    /// <param name="cancellationToken">A token to cancel it.</param>
    /// <returns>The group for each name, in the same order, or that a name can't be used.</returns>
    public async Task<Result<IReadOnlyList<AskedGroup>, PurchaseError>> AddAsync(IReadOnlyCollection<string?> names, CancellationToken cancellationToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            List<ProductGroup> asked = [];
            foreach (string? name in names)
            {
                Result<ProductGroup, PurchaseError> created = ProductGroup.Create(name);
                if (created.IsFailure)
                {
                    return created.Error;
                }

                asked.Add(created.Value);
            }

            string[] lowered = [.. asked.Select(group => group.Name.ToLower()).Distinct()];
            Dictionary<string, ProductGroup> known = await context.ProductGroups
                .AsNoTracking()
                .Where(group => lowered.Contains(group.Name.ToLower()))
                .ToDictionaryAsync(group => group.Name.ToLower(), cancellationToken);

            List<ProductGroup> added = [];
            List<AskedGroup> answers = [];
            foreach (ProductGroup group in asked)
            {
                bool isNew = known.TryAdd(group.Name.ToLower(), group);
                if (isNew)
                {
                    added.Add(group);
                }

                ProductGroup there = known[group.Name.ToLower()];
                answers.Add(new AskedGroup(there.Id, there.Name, isNew));
            }

            context.ProductGroups.AddRange(added);
            if (await context.TrySaveAsync(added, attempt, cancellationToken))
            {
                return answers;
            }
        }
    }

    /// <summary>
    /// Gives a group another name.
    /// </summary>
    /// <param name="id">The group.</param>
    /// <param name="name">The name.</param>
    /// <param name="cancellationToken">A token to cancel it.</param>
    /// <returns>The name as it is saved, or why it is refused: the group is gone, the name can't be used, or another group
    /// has it.</returns>
    public async Task<Result<string, PurchaseError>> RenameAsync(ProductGroupId id, string? name, CancellationToken cancellationToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            if (await FindAsync(id, cancellationToken) is not { } group)
            {
                return new ItemChangedError();
            }

            UnitResult<PurchaseError> renamed = group.Rename(name);
            if (renamed.IsFailure)
            {
                return renamed.Error;
            }

            string lowered = group.Name.ToLower();
            if (await context.ProductGroups.AsNoTracking().SingleOrDefaultAsync(other => other.Name.ToLower() == lowered && other.Id != id, cancellationToken) is { } other)
            {
                context.LetGo([group]);
                return new ProductGroupNameTakenError(other.Id, other.Name);
            }

            if (await context.TrySaveAsync([group], attempt, cancellationToken))
            {
                return group.Name;
            }
        }
    }

    /// <summary>
    /// Joins a group into another one. All of its products go to the other one, and it is gone.
    /// </summary>
    /// <param name="id">The group that goes.</param>
    /// <param name="otherId">The group that stays.</param>
    /// <param name="cancellationToken">A token to cancel it.</param>
    /// <returns>What was joined, or why it is refused: one of them is gone, or they are the same.</returns>
    public async Task<Result<JoinedGroups, PurchaseError>> JoinAsync(ProductGroupId id, ProductGroupId otherId, CancellationToken cancellationToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            if (await FindAsync(id, cancellationToken) is not { } group)
            {
                return new ItemChangedError();
            }

            if (await FindAsync(otherId, cancellationToken) is not { } other)
            {
                return new ProductGoneError("group");
            }

            List<Product> products = await context.Products.Where(product => product.GroupId == id).ToListAsync(cancellationToken);
            List<Spelling> spellings = await context.Spellings
                .Where(spelling => spelling.AddedGroup && context.Products.Any(product => product.Id == spelling.ProductId && product.GroupId == id))
                .ToListAsync(cancellationToken);
            UnitResult<PurchaseError> joined = group.JoinInto(other, products, spellings);
            if (joined.IsFailure)
            {
                return joined.Error;
            }

            context.ProductGroups.Remove(group);
            if (await context.TrySaveAsync([group, other, .. products, .. spellings], attempt, cancellationToken))
            {
                return new JoinedGroups(group.Name, other.Name, products.Count);
            }
        }
    }

    private Task<ProductGroup?> FindAsync(ProductGroupId id, CancellationToken cancellationToken) =>
        context.ProductGroups.SingleOrDefaultAsync(group => group.Id == id, cancellationToken);
}
