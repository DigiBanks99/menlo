using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Enums;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Insights.Entities;

/// <summary>
/// A year's result as it was worked out, which Insights shows until it is worked out again.
/// </summary>
public sealed class YearInsights : IAggregateRoot<int>, IAuditable
{
    private AuditInfo _audit;

    private YearInsights(int id, DateTimeOffset workedOutAt, string fingerprint, YearResult? result)
    {
        Id = id;
        WorkedOutAt = workedOutAt;
        Fingerprint = fingerprint;
        Result = result;
    }

    /// <summary>
    /// Gets the calendar year, which has one result.
    /// </summary>
    public int Id { get; }

    /// <summary>
    /// Gets when it was worked out.
    /// </summary>
    public DateTimeOffset WorkedOutAt { get; private set; }

    /// <summary>
    /// Gets the fingerprint of what it was worked out from, from <see cref="YearFingerprint"/>.
    /// </summary>
    public string Fingerprint { get; private set; }

    /// <summary>
    /// Gets the result, or <see langword="null"/> when an older version of the app kept one that can't be read any more.
    /// </summary>
    public YearResult? Result { get; private set; }

    /// <summary>
    /// Who created and last modified this, and when. The <see cref="IAuditable"/> members read from it.
    /// </summary>
    public AuditInfo AuditInfo => _audit;

    /// <inheritdoc />
    public UserId? CreatedBy => _audit.CreatedBy;

    /// <inheritdoc />
    public DateTimeOffset? CreatedAt => _audit.CreatedAt;

    /// <inheritdoc />
    public UserId? ModifiedBy => _audit.ModifiedBy;

    /// <inheritdoc />
    public DateTimeOffset? ModifiedAt => _audit.ModifiedAt;

    /// <summary>
    /// Keeps the first result of a year.
    /// </summary>
    /// <param name="result">The result.</param>
    /// <param name="fingerprint">The fingerprint of what it was worked out from.</param>
    /// <param name="at">When it was worked out.</param>
    public static YearInsights Of(YearResult result, string fingerprint, DateTimeOffset at) => new(result.Verdict.Year, at, fingerprint, result);

    /// <summary>
    /// Whether the year has to be worked out again.
    /// </summary>
    /// <param name="fingerprint">The fingerprint of what it would be worked out from now.</param>
    public bool IsOutdated(string fingerprint) => Result is null || Fingerprint != fingerprint;

    /// <summary>
    /// Puts a new result in the place of this one.
    /// </summary>
    /// <param name="result">The result of the same year.</param>
    /// <param name="fingerprint">The fingerprint of what it was worked out from.</param>
    /// <param name="at">When it was worked out.</param>
    /// <exception cref="ArgumentException">The result is of another year.</exception>
    public void Replace(YearResult result, string fingerprint, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.Verdict.Year != Id)
        {
            throw new ArgumentException($"A result of {result.Verdict.Year} can't replace one of {Id}.", nameof(result));
        }

        Result = result;
        Fingerprint = fingerprint;
        WorkedOutAt = at;
    }

    /// <inheritdoc />
    public void Audit(IAuditStampFactory factory, AuditOperation operation) =>
        _audit = _audit.Apply(factory.CreateStamp(), operation);
}
