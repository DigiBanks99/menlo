using CSharpFunctionalExtensions;
using Menlo.Application.GlobalVariables.EntityConfigurations;
using Menlo.Lib.Budget;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.Entities;
using Menlo.Lib.GlobalVariables.Enums;
using Menlo.Lib.GlobalVariables.Errors;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Menlo.Application.GlobalVariables;

/// <summary>
/// The global variables, kept in the database.
/// </summary>
/// <param name="context">Where the values are.</param>
/// <param name="time">The clock, which says what day it is.</param>
internal sealed class GlobalVariableStore(IGlobalVariableContext context, TimeProvider time) : IGlobalVariables
{
    /// <inheritdoc />
    public async Task<Dated<T>?> GetAsync<T>(DateOnly? on, CancellationToken cancellationToken)
        where T : IGlobalVariable
    {
        GlobalVariableKind kind = T.Kind;
        DateOnly date = on ?? BudgetCalendar.Today(time.GetUtcNow());

        GlobalVariableValue? found = await context.GlobalVariableValues
            .AsNoTracking()
            .Where(value => value.Kind == kind && value.CountsFrom <= date)
            .OrderByDescending(value => value.CountsFrom)
            .FirstOrDefaultAsync(cancellationToken);

        return found is null ? null : new Dated<T>((T)found.Value.Value!, found.CountsFrom);
    }

    /// <inheritdoc />
    public async Task<Result<GlobalVariableValueId, GlobalVariableError>> AddAsync(
        GlobalVariable value,
        DateOnly countsFrom,
        CancellationToken cancellationToken)
    {
        GlobalVariableKind kind = value.Kind;
        if (await context.GlobalVariableValues.AnyAsync(v => v.Kind == kind && v.CountsFrom == countsFrom, cancellationToken))
        {
            return new DateTakenError(kind, countsFrom);
        }

        GlobalVariableValue added = GlobalVariableValue.Create(value, countsFrom);
        context.GlobalVariableValues.Add(added);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsTheDateTaken(exception))
        {
            // Someone else saved a value for the same date between the check and the save
            context.GlobalVariableValues.Entry(added).State = EntityState.Detached;
            return new DateTakenError(kind, countsFrom);
        }

        return added.Id;
    }

    private static bool IsTheDateTaken(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: GlobalVariableValueEntityTypeConfiguration.DateIndexName
        };
}
