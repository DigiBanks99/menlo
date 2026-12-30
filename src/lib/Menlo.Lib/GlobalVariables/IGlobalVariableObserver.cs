using Menlo.Lib.GlobalVariables.ValueObjects;

namespace Menlo.Lib.GlobalVariables;

/// <summary>
/// A feature that works something out from a global variable and keeps the result. It is told of every value that is added,
/// corrected or removed, so the result is never behind the figure.
/// </summary>
public interface IGlobalVariableObserver
{
    /// <summary>
    /// Works the feature's results out again, before the change is saved. What it changes is saved with the value, or not at
    /// all, so it doesn't save anything itself. When it throws, the value isn't saved either.
    /// </summary>
    /// <param name="change">What changes.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>A sentence for the person about each result that changed, or none.</returns>
    Task<IReadOnlyList<string>> BeforeSavingAsync(GlobalVariableChange change, CancellationToken cancellationToken);
}
