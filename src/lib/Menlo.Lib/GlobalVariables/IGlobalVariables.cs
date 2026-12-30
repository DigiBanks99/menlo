using CSharpFunctionalExtensions;
using Menlo.Lib.GlobalVariables.Enums;
using Menlo.Lib.GlobalVariables.Errors;
using Menlo.Lib.GlobalVariables.ValueObjects;

namespace Menlo.Lib.GlobalVariables;

/// <summary>
/// The global variables, as every feature asks for them and changes them. What a value means for a budget, a payslip or a
/// loan is decided by the feature that asks. Every <see cref="IGlobalVariableObserver"/> is told of a change before it is
/// saved, and what they change is saved with it.
/// </summary>
public interface IGlobalVariables
{
    /// <summary>
    /// Reads the value of one variable on a date: the latest one that counts from that date or before it.
    /// </summary>
    /// <typeparam name="T">The variable, such as <see cref="InterestRate"/>.</typeparam>
    /// <param name="on">The date, or <see langword="null"/> for today in South Africa.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The value and the date it counts from, or <see langword="null"/> when no value counts on that date.</returns>
    Task<Dated<T>?> GetAsync<T>(DateOnly? on, CancellationToken cancellationToken)
        where T : IGlobalVariable;

    /// <summary>
    /// Adds a value that counts from a date, until the next one starts.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="countsFrom">The date it counts from, which may be in the past or the future.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>What was saved, or why nothing was: the variable has a value from that date, the value names someone who isn't a
    /// member, or someone else changed a budget it changes.</returns>
    Task<Result<GlobalVariableSaved, GlobalVariableError>> AddAsync(
        GlobalVariable value,
        DateOnly countsFrom,
        CancellationToken cancellationToken);

    /// <summary>
    /// Lists every value of a variable, the latest date first.
    /// </summary>
    /// <param name="kind">The variable.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    Task<IReadOnlyList<GlobalVariableEntry>> HistoryAsync(GlobalVariableKind kind, CancellationToken cancellationToken);

    /// <summary>
    /// Corrects a value, its date, or both.
    /// </summary>
    /// <param name="id">The value's ID.</param>
    /// <param name="version">The version that was corrected, from <see cref="HistoryAsync"/>.</param>
    /// <param name="value">The new value, of the same variable.</param>
    /// <param name="countsFrom">The date it counts from.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>
    /// What was saved, or why nothing was: the value doesn't exist, someone else has changed it or a budget it changes since,
    /// the variable has another value from that date, or the new value names someone who isn't a member.
    /// </returns>
    Task<Result<GlobalVariableSaved, GlobalVariableError>> CorrectAsync(
        GlobalVariableValueId id,
        uint version,
        GlobalVariable value,
        DateOnly countsFrom,
        CancellationToken cancellationToken);

    /// <summary>
    /// Removes a value for good. The one before it then counts again.
    /// </summary>
    /// <param name="id">The value's ID.</param>
    /// <param name="version">The version to remove, from <see cref="HistoryAsync"/>.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>What was removed, or why nothing was: the value doesn't exist, or someone else has changed it or a budget it
    /// changes since.</returns>
    Task<Result<GlobalVariableSaved, GlobalVariableError>> RemoveAsync(GlobalVariableValueId id, uint version, CancellationToken cancellationToken);
}
