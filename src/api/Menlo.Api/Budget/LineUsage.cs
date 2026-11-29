using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Api.Budget;

/// <summary>
/// What a line is already used for, which decides whether it can be removed.
/// </summary>
/// <param name="HasPayments">Whether any payment was recorded against the line.</param>
/// <param name="HasFrozenPlannedAmount">Whether the line has a non-zero planned amount in a frozen month.</param>
public sealed record LineUsage(bool HasPayments, bool HasFrozenPlannedAmount);

/// <summary>
/// Tells what a line is used for. Payments and planned amounts are stored elsewhere than the budget, so removing a
/// line asks here.
/// </summary>
public interface ILineUsage
{
    /// <summary>
    /// Finds what a line is used for.
    /// </summary>
    /// <param name="lineId">The line.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>Whether the line has payments, or a non-zero planned amount in a frozen month.</returns>
    Task<LineUsage> OfAsync(LineId lineId, CancellationToken cancellationToken);
}

/// <summary>
/// Reports every line as unused, until payments and planned amounts exist to be asked about. Planned amounts come
/// with committing a category's form, and payments after it; each joins the rule when it exists.
/// </summary>
public sealed class UnusedLines : ILineUsage
{
    /// <inheritdoc />
    public Task<LineUsage> OfAsync(LineId lineId, CancellationToken cancellationToken) =>
        Task.FromResult(new LineUsage(HasPayments: false, HasFrozenPlannedAmount: false));
}
