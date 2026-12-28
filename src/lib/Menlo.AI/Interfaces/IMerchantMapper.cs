using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.AI.Interfaces;

/// <summary>
/// Suggests a budget line for merchants a household hasn't put on one before, with the chat model: one short text call,
/// with the reply limited by a JSON schema to the lines offered, or "unsorted". Only the merchants' descriptions and the
/// lines' names go to the model, never amounts, dates or members.
/// </summary>
/// <remarks>
/// It goes through <see cref="IModelGate"/>, and <c>Menlo:AI:MappingTimeout</c> starts once the call is through the
/// gate. Any exception other than the ones below means the model could not be reached or failed to answer.
/// </remarks>
public interface IMerchantMapper
{
    /// <summary>The most merchants one call may ask about, which keeps it short on CPU.</summary>
    const int MaxMerchants = 20;

    /// <summary>
    /// Suggests a line for each merchant. One it isn't sure about, and a reply that can't be understood, come back as null,
    /// not as an error.
    /// </summary>
    /// <param name="merchants">The merchants as a bank statement describes them, at most <see cref="MaxMerchants"/>.</param>
    /// <param name="lines">The lines it may choose from.</param>
    /// <param name="cancellationToken">Stops waiting for the gate or the model.</param>
    /// <returns>One line or null per merchant, in the same order.</returns>
    /// <exception cref="TimeoutException">The model did not answer within <c>Menlo:AI:MappingTimeout</c>.</exception>
    Task<IReadOnlyList<LineId?>> MapAsync(
        IReadOnlyList<string> merchants,
        IReadOnlyList<LineOption> lines,
        CancellationToken cancellationToken = default);
}
