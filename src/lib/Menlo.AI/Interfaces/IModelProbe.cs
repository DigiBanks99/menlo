namespace Menlo.AI.Interfaces;

/// <summary>
/// Whether the model server answers.
/// </summary>
public interface IModelProbe
{
    /// <summary>
    /// Asks the model server whether it is there.
    /// </summary>
    Task<bool> IsAvailableAsync(CancellationToken cancellationToken);
}
