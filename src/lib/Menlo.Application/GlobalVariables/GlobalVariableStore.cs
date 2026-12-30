using CSharpFunctionalExtensions;
using Menlo.Application.Auth;
using Menlo.Application.Budget;
using Menlo.Application.GlobalVariables.EntityConfigurations;
using Menlo.Lib.Budget;
using Menlo.Lib.Common.ValueObjects;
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
/// <param name="users">The members, whom a value can name.</param>
/// <param name="time">The clock, which says what day it is.</param>
/// <param name="observers">The features that work something out from a variable.</param>
internal sealed class GlobalVariableStore(
    IGlobalVariableContext context,
    IUserContext users,
    TimeProvider time,
    IEnumerable<IGlobalVariableObserver> observers) : IGlobalVariables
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
    public async Task<Result<GlobalVariableSaved, GlobalVariableError>> AddAsync(
        GlobalVariable value,
        DateOnly countsFrom,
        CancellationToken cancellationToken)
    {
        GlobalVariableKind kind = value.Kind;
        if (await context.GlobalVariableValues.AnyAsync(v => v.Kind == kind && v.CountsFrom == countsFrom, cancellationToken))
        {
            return new DateTakenError(kind, countsFrom);
        }

        if (await UnknownMemberAsync(value, cancellationToken) is { } unknown)
        {
            return unknown;
        }

        GlobalVariableValue added = GlobalVariableValue.Create(value, countsFrom);
        context.GlobalVariableValues.Add(added);

        return await SaveAsync(added, new Dated<GlobalVariable>(value, countsFrom), cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<GlobalVariableEntry>> HistoryAsync(GlobalVariableKind kind, CancellationToken cancellationToken)
    {
        var found = await context.GlobalVariableValues
            .AsNoTracking()
            .Where(value => value.Kind == kind)
            .OrderByDescending(value => value.CountsFrom)
            .Select(value => new
            {
                Entity = value,
                Version = EF.Property<uint>(value, GlobalVariableValueEntityTypeConfiguration.VersionProperty)
            })
            .ToListAsync(cancellationToken);

        return
        [
            .. found.Select(row => new GlobalVariableEntry(
                row.Entity.Id,
                row.Entity.Value,
                row.Entity.CountsFrom,
                row.Version,
                row.Entity.ModifiedBy ?? row.Entity.CreatedBy,
                row.Entity.ModifiedAt ?? row.Entity.CreatedAt))
        ];
    }

    /// <inheritdoc />
    public async Task<Result<GlobalVariableSaved, GlobalVariableError>> CorrectAsync(
        GlobalVariableValueId id,
        uint version,
        GlobalVariable value,
        DateOnly countsFrom,
        CancellationToken cancellationToken)
    {
        Result<GlobalVariableValue, GlobalVariableError> found = await FindAsync(id, version, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        GlobalVariableKind kind = found.Value.Kind;
        if (await context.GlobalVariableValues.AnyAsync(v => v.Id != id && v.Kind == kind && v.CountsFrom == countsFrom, cancellationToken))
        {
            return new DateTakenError(kind, countsFrom);
        }

        if (await UnknownMemberAsync(value, cancellationToken) is { } unknown)
        {
            return unknown;
        }

        found.Value.Correct(value, countsFrom);
        return await SaveAsync(found.Value, new Dated<GlobalVariable>(value, countsFrom), cancellationToken);
    }

    /// <inheritdoc />
    public async Task<Result<GlobalVariableSaved, GlobalVariableError>> RemoveAsync(GlobalVariableValueId id, uint version, CancellationToken cancellationToken)
    {
        Result<GlobalVariableValue, GlobalVariableError> found = await FindAsync(id, version, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        context.GlobalVariableValues.Remove(found.Value);
        return await SaveAsync(found.Value, after: null, cancellationToken);
    }

    // The value to change, when it is still as it was when the person read it
    private async Task<Result<GlobalVariableValue, GlobalVariableError>> FindAsync(
        GlobalVariableValueId id,
        uint version,
        CancellationToken cancellationToken)
    {
        GlobalVariableValue? found = await context.GlobalVariableValues.SingleOrDefaultAsync(value => value.Id == id, cancellationToken);
        if (found is null)
        {
            return new ValueNotFoundError(id);
        }

        uint current = context.GlobalVariableValues.Entry(found)
            .Property<uint>(GlobalVariableValueEntityTypeConfiguration.VersionProperty).CurrentValue;
        return current == version ? found : new ValueChangedError();
    }

    // Who a value names that isn't a member, or null when it names nobody else
    private async Task<UnknownMemberError?> UnknownMemberAsync(GlobalVariable value, CancellationToken cancellationToken)
    {
        UserId[] named = value switch
        {
            InterestRate => [],
            InflationRate => [],
            SalaryIncrease salary => [.. salary.Increases.Select(increase => increase.Member).Distinct()]
        };
        if (named.Length == 0)
        {
            return null;
        }

        List<UserId> known = await users.Users.Where(user => named.Contains(user.Id)).Select(user => user.Id).ToListAsync(cancellationToken);
        UserId[] unknown = [.. named.Except(known)];
        return unknown.Length == 0 ? null : new UnknownMemberError(unknown[0]);
    }

    // Tells the features what the value is about to be, or null when it goes, and saves what they change with it. Someone else
    // can still save between the checks and the save. The database then refuses everything, and everything is let go so that
    // it isn't saved with something else
    private async Task<Result<GlobalVariableSaved, GlobalVariableError>> SaveAsync(
        GlobalVariableValue value,
        Dated<GlobalVariable>? after,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string> messages = await TellAsync(value, after, cancellationToken);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return new GlobalVariableSaved(value.Id, messages);
        }
        catch (DbUpdateConcurrencyException exception) when (exception.Entries.Any(entry => entry.Entity is GlobalVariableValue))
        {
            LetGo();
            return await context.GlobalVariableValues.AnyAsync(v => v.Id == value.Id, cancellationToken)
                ? new ValueChangedError()
                : new ValueNotFoundError(value.Id);
        }
        catch (DbUpdateException exception) when (IsTheDateTaken(exception))
        {
            LetGo();
            return new DateTakenError(value.Kind, value.CountsFrom);
        }
        catch (DbUpdateException exception) when (BudgetConflicts.IsConflict(exception))
        {
            LetGo();
            return new PlanChangedError();
        }

        void LetGo() => context.GlobalVariableValues.Entry(value).Context.ChangeTracker.Clear();
    }

    private async Task<IReadOnlyList<string>> TellAsync(GlobalVariableValue value, Dated<GlobalVariable>? after, CancellationToken cancellationToken)
    {
        GlobalVariableKind kind = value.Kind;
        List<GlobalVariableValue> saved = await context.GlobalVariableValues
            .AsNoTracking()
            .Where(v => v.Kind == kind)
            .ToListAsync(cancellationToken);
        IEnumerable<Dated<GlobalVariable>> others = saved.Where(v => v.Id != value.Id).Select(AsDated);
        GlobalVariableChange change = new(
            kind,
            [.. saved.Select(AsDated)],
            after is null ? [.. others] : [.. others, after]);

        List<string> messages = [];
        foreach (IGlobalVariableObserver observer in observers)
        {
            messages.AddRange(await observer.BeforeSavingAsync(change, cancellationToken));
        }

        return messages;

        static Dated<GlobalVariable> AsDated(GlobalVariableValue v) => new(v.Value, v.CountsFrom);
    }

    private static bool IsTheDateTaken(DbUpdateException exception) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: GlobalVariableValueEntityTypeConfiguration.DateIndexName
        };
}
