using Menlo.Api.Auth;
using Menlo.Api.Budget;
using Microsoft.AspNetCore.Http.Features;
using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The proposals a member has switched on, per year, first switched on first. While any are on, the grid previews them.
/// Like <see cref="BudgetWork"/> it is kept in the member's session on the server, so it is theirs alone and lasts as
/// long as their browser session. Nothing is stored in the budget.
/// </summary>
internal static class BudgetSwitchedOn
{
    private const char Separator = ',';

    /// <summary>
    /// The proposals the signed-in member has switched on in a year, in the order they were switched on. A proposal
    /// that has since been dismissed or committed, by anyone, is forgotten.
    /// </summary>
    public static async Task<IReadOnlyList<Guid>> IdsAsync(
        HttpContext context,
        int year,
        BudgetProposalHandlers proposals,
        CancellationToken cancellationToken)
    {
        if (SessionOf(context) is not { } session || KeyOf(context, year) is not { } key)
        {
            return [];
        }

        await session.LoadAsync(cancellationToken);
        IReadOnlyList<Guid> stored = Read(session, key);
        if (stored.Count == 0)
        {
            return stored;
        }

        HashSet<Guid> existing = [.. (await proposals.ListAsync(year, cancellationToken))?.Select(p => p.Id) ?? []];
        IReadOnlyList<Guid> kept = [.. stored.Where(existing.Contains)];
        if (kept.Count != stored.Count)
        {
            Write(session, key, kept);
        }

        return kept;
    }

    /// <summary>
    /// Switches a proposal on, after the ones already on. Returns false when there is no signed-in member to keep it for.
    /// </summary>
    public static async Task<bool> SwitchOnAsync(HttpContext context, int year, Guid proposalId, CancellationToken cancellationToken)
    {
        if (SessionOf(context) is not { } session || KeyOf(context, year) is not { } key)
        {
            return false;
        }

        await session.LoadAsync(cancellationToken);
        IReadOnlyList<Guid> stored = Read(session, key);
        if (!stored.Contains(proposalId))
        {
            Write(session, key, [.. stored, proposalId]);
        }

        return true;
    }

    /// <summary>Switches a proposal off, whether or not it was on.</summary>
    public static async Task SwitchOffAsync(HttpContext context, int year, Guid proposalId, CancellationToken cancellationToken)
    {
        if (SessionOf(context) is not { } session || KeyOf(context, year) is not { } key)
        {
            return;
        }

        await session.LoadAsync(cancellationToken);
        IReadOnlyList<Guid> stored = Read(session, key);
        if (stored.Contains(proposalId))
        {
            Write(session, key, [.. stored.Where(id => id != proposalId)]);
        }
    }

    /// <summary>Switches every proposal of a year off.</summary>
    public static void SwitchOffAll(HttpContext context, int year)
    {
        if (SessionOf(context) is { } session && KeyOf(context, year) is { } key)
        {
            session.Remove(key);
        }
    }

    private static IReadOnlyList<Guid> Read(ISession session, string key) =>
        [
            .. (session.GetString(key) ?? string.Empty)
                .Split(Separator, StringSplitOptions.RemoveEmptyEntries)
                .Select(part => Guid.TryParse(part, out Guid id) ? id : Guid.Empty)
                .Where(id => id != Guid.Empty)
                .Distinct()
        ];

    private static void Write(ISession session, string key, IReadOnlyList<Guid> ids)
    {
        if (ids.Count == 0)
        {
            session.Remove(key);
        }
        else
        {
            session.SetString(key, string.Join(Separator, ids));
        }
    }

    // Without session middleware, as in a test host that leaves it out, nothing is kept
    private static ISession? SessionOf(HttpContext context) => context.Features.Get<ISessionFeature>()?.Session;

    private static string? KeyOf(HttpContext context, int year) =>
        UserSessionClaims.FindUserId(context.User) is { } user
            ? $"budget:on:{user.Value:N}:{year.ToString(CultureInfo.InvariantCulture)}"
            : null;
}
