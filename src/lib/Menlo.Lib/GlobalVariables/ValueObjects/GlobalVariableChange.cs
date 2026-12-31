using Menlo.Lib.GlobalVariables.Enums;

namespace Menlo.Lib.GlobalVariables.ValueObjects;

/// <summary>
/// A change to the values of one global variable that is about to be saved.
/// </summary>
/// <param name="Kind">The variable.</param>
/// <param name="ValuesBefore">Its values before the change, in any order.</param>
/// <param name="ValuesAfter">Its values after the change, in any order.</param>
public sealed record GlobalVariableChange(
    GlobalVariableKind Kind,
    IReadOnlyCollection<Dated<GlobalVariable>> ValuesBefore,
    IReadOnlyCollection<Dated<GlobalVariable>> ValuesAfter)
{
    /// <summary>
    /// The value that counted on a date before the change, or <see langword="null"/> when there was none.
    /// </summary>
    /// <typeparam name="T">The variable, which is the one of <see cref="Kind"/>.</typeparam>
    /// <param name="on">The date.</param>
    public Dated<T>? Before<T>(DateOnly on) where T : IGlobalVariable => On<T>(ValuesBefore, on);

    /// <summary>
    /// The value that counts on a date after the change, or <see langword="null"/> when there is none.
    /// </summary>
    /// <typeparam name="T">The variable, which is the one of <see cref="Kind"/>.</typeparam>
    /// <param name="on">The date.</param>
    public Dated<T>? After<T>(DateOnly on) where T : IGlobalVariable => On<T>(ValuesAfter, on);

    /// <summary>
    /// Every value after the change, the first date first.
    /// </summary>
    /// <typeparam name="T">The variable, which is the one of <see cref="Kind"/>.</typeparam>
    public IReadOnlyList<Dated<T>> AllAfter<T>() where T : IGlobalVariable =>
        [.. ValuesAfter.OrderBy(value => value.CountsFrom).Select(value => new Dated<T>((T)value.Value.Value!, value.CountsFrom))];

    private static Dated<T>? On<T>(IEnumerable<Dated<GlobalVariable>> values, DateOnly on) where T : IGlobalVariable =>
        values.Where(value => value.CountsFrom <= on).MaxBy(value => value.CountsFrom) is { } found
            ? new Dated<T>((T)found.Value.Value!, found.CountsFrom)
            : null;
}
