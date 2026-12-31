using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Menlo.Application.Purchases;

/// <summary>
/// Saves changes to what was bought, its products and their groups when another member may change the same at that moment.
/// </summary>
internal static class PurchaseSaves
{
    // A save that lost a race is worked out again from what is there now. More than one other member at the same moment is
    // already rare in a household
    private const int Attempts = 3;

    /// <summary>
    /// Saves, unless someone else changed the same thing first. The changes are let go then, so they can be worked out again.
    /// </summary>
    /// <param name="context">Where the changes are.</param>
    /// <param name="changed">Everything that was loaded or added to make them.</param>
    /// <param name="attempt">Which attempt this is, from 1. The last one throws when it loses.</param>
    /// <param name="cancellationToken">A token to cancel it.</param>
    /// <returns>Whether it is saved.</returns>
    public static async Task<bool> TrySaveAsync(this IPurchaseContext context, IReadOnlyCollection<object> changed, int attempt, CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception) when (attempt < Attempts && IsLostRace(exception))
        {
            context.LetGo(changed);
            return false;
        }
    }

    /// <summary>Forgets what was loaded, with its changes.</summary>
    public static void LetGo(this IPurchaseContext context, IEnumerable<object> loaded)
    {
        foreach (object entity in loaded)
        {
            context.Entry(entity).State = EntityState.Detached;
        }
    }

    private static bool IsLostRace(DbUpdateException exception) => exception is DbUpdateConcurrencyException
        || exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation };
}
