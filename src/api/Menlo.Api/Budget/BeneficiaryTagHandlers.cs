using CSharpFunctionalExtensions;
using Menlo.Application.Budget;
using Menlo.Application.Budget.EntityConfigurations;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Menlo.Api.Budget;

/// <summary>
/// What can be done with beneficiary tags: named stand-ins for people who don't sign in, typed once and reused by the
/// lines of every budget. The JSON endpoints call these, and so will the budget page.
/// </summary>
public sealed class BeneficiaryTagHandlers(IBudgetContext context)
{
    /// <summary>
    /// Lists the beneficiary tags, by name.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The tags.</returns>
    public async Task<IReadOnlyList<BeneficiaryTagDto>> ListAsync(CancellationToken cancellationToken)
    {
        List<BeneficiaryTag> tags = await context.BeneficiaryTags.AsNoTracking().ToListAsync(cancellationToken);

        return tags
            .OrderBy(tag => tag.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(tag => tag.Id.Value)
            .Select(ToDto)
            .ToList();
    }

    /// <summary>
    /// Gets a beneficiary tag.
    /// </summary>
    /// <param name="id">The tag's ID.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The tag, or <see langword="null"/> when there is none with that ID.</returns>
    public async Task<BeneficiaryTagDto?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        BeneficiaryTagId tagId = new(id);
        BeneficiaryTag? tag = await context.BeneficiaryTags
            .AsNoTracking()
            .SingleOrDefaultAsync(t => t.Id == tagId, cancellationToken);

        return tag is null ? null : ToDto(tag);
    }

    /// <summary>
    /// Creates a beneficiary tag.
    /// </summary>
    /// <param name="name">The tag's name.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The new tag, or why it can't be created: the name is blank, too long or taken by another tag, ignoring
    /// case.</returns>
    public async Task<Result<BeneficiaryTagDto, BudgetError>> CreateAsync(string? name, CancellationToken cancellationToken)
    {
        Result<BeneficiaryTag, BudgetError> created = BeneficiaryTag.Create(name);
        if (created.IsFailure)
        {
            return created.Error;
        }

        if (await IsTakenAsync(created.Value.Name, except: default, cancellationToken))
        {
            return new BeneficiaryTagNameTakenError(created.Value.Name);
        }

        context.BeneficiaryTags.Add(created.Value);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsTheNameTaken(exception))
        {
            // Someone else saved the same name between the check and the save
            context.BeneficiaryTags.Entry(created.Value).State = EntityState.Detached;
            return new BeneficiaryTagNameTakenError(created.Value.Name);
        }

        return ToDto(created.Value);
    }

    /// <summary>
    /// Creates a beneficiary tag and then does something with it, such as saving a line for it, in one transaction: if
    /// the tag can't be created or <paramref name="then"/> fails, the tag isn't kept.
    /// </summary>
    /// <typeparam name="T">What <paramref name="then"/> gives.</typeparam>
    /// <param name="name">The tag's name.</param>
    /// <param name="then">What to do with the new tag.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>What <paramref name="then"/> gave, or why the tag can't be created.</returns>
    public async Task<Result<T, BudgetError>> CreateThenAsync<T>(
        string? name,
        Func<BeneficiaryTagDto, Task<Result<T, BudgetError>>> then,
        CancellationToken cancellationToken)
    {
        await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        Result<BeneficiaryTagDto, BudgetError> created = await CreateAsync(name, cancellationToken);
        if (created.IsFailure)
        {
            return created.Error;
        }

        Result<T, BudgetError> result = await then(created.Value);
        if (result.IsFailure)
        {
            // The tag was saved inside the transaction, so refusing the line takes it back
            await transaction.RollbackAsync(cancellationToken);
            return result;
        }

        await transaction.CommitAsync(cancellationToken);

        return result;
    }

    /// <summary>
    /// Renames a beneficiary tag. It keeps its identity, so every line that uses it follows.
    /// </summary>
    /// <param name="id">The tag's ID.</param>
    /// <param name="name">The new name.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The renamed tag, or why it can't be renamed: there is no such tag, or the name is blank, too long or
    /// taken by another tag, ignoring case.</returns>
    public async Task<Result<BeneficiaryTagDto, BudgetError>> RenameAsync(
        Guid id,
        string? name,
        CancellationToken cancellationToken)
    {
        BeneficiaryTagId tagId = new(id);
        BeneficiaryTag? tag = await context.BeneficiaryTags.SingleOrDefaultAsync(t => t.Id == tagId, cancellationToken);
        if (tag is null)
        {
            return new BeneficiaryTagNotFoundError(tagId);
        }

        UnitResult<BudgetError> renamed = tag.Rename(name);
        if (renamed.IsFailure)
        {
            return renamed.Error;
        }

        // Another tag's name is taken; the tag's own name in another case is not
        if (await IsTakenAsync(tag.Name, except: tagId, cancellationToken))
        {
            context.BeneficiaryTags.Entry(tag).State = EntityState.Detached;
            return new BeneficiaryTagNameTakenError(tag.Name);
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsTheNameTaken(exception))
        {
            // Someone else saved the same name between the check and the save
            context.BeneficiaryTags.Entry(tag).State = EntityState.Detached;
            return new BeneficiaryTagNameTakenError(tag.Name);
        }

        return ToDto(tag);
    }

    private async Task<bool> IsTakenAsync(string name, BeneficiaryTagId except, CancellationToken cancellationToken)
    {
        string lowered = name.ToLowerInvariant();

        return await context.BeneficiaryTags
            .AsNoTracking()
            .AnyAsync(tag => tag.Name.ToLower() == lowered && tag.Id != except, cancellationToken);
    }

    private static bool IsTheNameTaken(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: BeneficiaryTagEntityTypeConfiguration.NameIndexName
        };

    private static BeneficiaryTagDto ToDto(BeneficiaryTag tag) => new(tag.Id.Value, tag.Name);
}
