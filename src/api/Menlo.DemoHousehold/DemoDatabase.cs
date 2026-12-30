using Menlo.Application.Common;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace Menlo.DemoHousehold;

/// <summary>
/// Puts a made-up household in the database that is only for that.
/// </summary>
/// <param name="db">The database.</param>
/// <param name="globalVariables">Saves the household's inflation.</param>
public sealed class DemoDatabase(MenloDbContext db, IGlobalVariables globalVariables)
{
    /// <summary>The only database that is ever emptied and filled.</summary>
    public const string Name = "menlo-demo";

    // Every table except the list of migrations, so that a table added later is emptied too
    private const string EmptyEveryTable = """
        DO $$
        BEGIN
            EXECUTE (
                SELECT 'TRUNCATE ' || string_agg(format('%I.%I', schemaname, tablename), ', ')
                FROM pg_tables
                WHERE schemaname NOT IN ('pg_catalog', 'information_schema') AND tablename <> '__EFMigrationsHistory');
        END $$;
        """;

    /// <summary>
    /// Refuses any environment that isn't Development, and any database that isn't <see cref="Name"/>.
    /// </summary>
    /// <param name="environment">The environment's name.</param>
    /// <param name="connectionString">The database's connection string.</param>
    /// <exception cref="InvalidOperationException">It is refused.</exception>
    public static void EnsureAllowed(string environment, string? connectionString)
    {
        if (!string.Equals(environment, Environments.Development, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"The made-up household is only for the Development environment, not '{environment}'.");
        }

        string? database = new NpgsqlConnectionStringBuilder(connectionString).Database;
        if (!string.Equals(database, Name, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"The made-up household only goes in the database '{Name}', not '{database}'. Nothing was changed.");
        }
    }

    /// <summary>
    /// Empties the database and saves a household in it, all or nothing.
    /// </summary>
    /// <param name="household">The household.</param>
    /// <param name="environment">The environment's name.</param>
    /// <param name="cancellationToken">A token to cancel it.</param>
    /// <exception cref="InvalidOperationException">The environment or the database isn't the right one.</exception>
    public async Task FillAsync(MadeUpHousehold household, string environment, CancellationToken cancellationToken)
    {
        EnsureAllowed(environment, db.Database.GetConnectionString());

        await db.Database.MigrateAsync(cancellationToken);
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(EmptyEveryTable, cancellationToken);

        db.Users.AddRange(household.Members);
        db.Budgets.AddRange(household.Budgets);
        db.Payments.AddRange(household.Payments);
        db.Statements.AddRange(household.Statements);
        await db.SaveChangesAsync(cancellationToken);

        foreach (Dated<InflationRate> inflation in household.Inflation)
        {
            _ = (await globalVariables.AddAsync(inflation.Value, inflation.CountsFrom, cancellationToken)).Value;
        }

        await transaction.CommitAsync(cancellationToken);
    }
}
