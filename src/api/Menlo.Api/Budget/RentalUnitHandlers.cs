using CSharpFunctionalExtensions;
using Menlo.Application.Budget;
using Menlo.Application.Budget.EntityConfigurations;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Menlo.Api.Budget;

/// <summary>
/// What can be done with the household's rental units. The JSON endpoints call these, and so will the budget page.
/// </summary>
public sealed class RentalUnitHandlers(IBudgetContext context)
{
    /// <summary>
    /// Adds a rental unit to the household.
    /// </summary>
    /// <param name="name">Its name.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>
    /// and saves the context itself, and a name taken at that save is its to handle.</param>
    /// <returns>The new rental unit, or why it can't be added: the name is blank, too long or another unit's, ignoring
    /// case.</returns>
    public async Task<Result<RentalUnitDto, BudgetError>> CreateAsync(string? name, CancellationToken cancellationToken, bool save = true)
    {
        Result<RentalUnit, BudgetError> created = RentalUnit.Create(name);
        if (created.IsFailure)
        {
            return created.Error;
        }

        if (await IsTakenAsync(created.Value.Name, except: default, cancellationToken))
        {
            return new RentalUnitNameTakenError(created.Value.Name);
        }

        context.RentalUnits.Add(created.Value);
        if (!save)
        {
            return ToDto(created.Value);
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsTheNameTaken(exception))
        {
            // Someone else saved the same name between the check and the save
            context.RentalUnits.Entry(created.Value).State = EntityState.Detached;
            return new RentalUnitNameTakenError(created.Value.Name);
        }

        return ToDto(created.Value);
    }

    /// <summary>
    /// Lists the household's rental units, by name.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>Every rental unit.</returns>
    public async Task<IReadOnlyList<RentalUnitDto>> ListAsync(CancellationToken cancellationToken)
    {
        List<RentalUnit> units = await context.RentalUnits.AsNoTracking().ToListAsync(cancellationToken);

        return units
            .OrderBy(unit => unit.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(unit => unit.Id.Value)
            .Select(ToDto)
            .ToList();
    }

    /// <summary>
    /// Finds a rental unit this request added or renamed and has not saved yet, by name, trimmed and ignoring case.
    /// </summary>
    /// <param name="name">The rental unit's name.</param>
    /// <returns>The rental unit's ID, or <see langword="null"/> when this request has no such unsaved unit.</returns>
    public Guid? FindPending(string? name) =>
        context.RentalUnits.Local
            .FirstOrDefault(unit => string.Equals(unit.Name.Trim(), (name ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase))
            ?.Id.Value;

    /// <summary>
    /// Gets a rental unit.
    /// </summary>
    /// <param name="id">The rental unit's ID.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The rental unit, or <see langword="null"/> when there is none with that ID.</returns>
    public async Task<RentalUnitDto?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        RentalUnitId unitId = new(id);
        RentalUnit? unit = await context.RentalUnits
            .AsNoTracking()
            .SingleOrDefaultAsync(u => u.Id == unitId, cancellationToken);

        return unit is null ? null : ToDto(unit);
    }

    /// <summary>
    /// Changes a rental unit. Renaming it is an edit, not a dated change, and never changes its identity.
    /// </summary>
    /// <param name="id">The rental unit's ID.</param>
    /// <param name="name">Its new name, or <see langword="null"/> to keep the name it has.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>
    /// and saves the context itself, and a name taken at that save is its to handle.</param>
    /// <returns>
    /// The changed rental unit, or why it can't be changed: there is no such rental unit, or the name is blank, too long
    /// or another unit's, ignoring case.
    /// </returns>
    public async Task<Result<RentalUnitDto, BudgetError>> UpdateAsync(
        Guid id,
        string? name,
        CancellationToken cancellationToken,
        bool save = true)
    {
        RentalUnitId unitId = new(id);
        RentalUnit? unit = await context.RentalUnits.SingleOrDefaultAsync(u => u.Id == unitId, cancellationToken);
        if (unit is null)
        {
            return new RentalUnitNotFoundError(unitId);
        }

        if (name is not null)
        {
            UnitResult<BudgetError> renamed = unit.Rename(name);
            if (renamed.IsFailure)
            {
                return renamed.Error;
            }

            // Another unit's name is taken; the unit's own name in another case is not
            if (await IsTakenAsync(unit.Name, except: unitId, cancellationToken))
            {
                context.RentalUnits.Entry(unit).State = EntityState.Detached;
                return new RentalUnitNameTakenError(unit.Name);
            }
        }

        if (!save)
        {
            return ToDto(unit);
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsTheNameTaken(exception))
        {
            // Someone else saved the same name between the check and the save
            context.RentalUnits.Entry(unit).State = EntityState.Detached;
            return new RentalUnitNameTakenError(unit.Name);
        }

        return ToDto(unit);
    }

    private async Task<bool> IsTakenAsync(string name, RentalUnitId except, CancellationToken cancellationToken)
    {
        string lowered = name.ToLowerInvariant();

        // Units added or renamed in this request and not yet saved count too
        return context.RentalUnits.Local.Any(unit => unit.Name.ToLower() == lowered && unit.Id != except)
            || await context.RentalUnits
                .AsNoTracking()
                .AnyAsync(unit => unit.Name.ToLower() == lowered && unit.Id != except, cancellationToken);
    }

    private static bool IsTheNameTaken(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: RentalUnitEntityTypeConfiguration.NameIndexName
        };

    private static RentalUnitDto ToDto(RentalUnit unit) => new(unit.Id.Value, unit.Name);
}
