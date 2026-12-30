using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Enums;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Insights.Entities;

/// <summary>
/// What the model wrote from some facts, so that the same facts don't cost it twice. Every text in it passed the check.
/// </summary>
public sealed class KeptText : IAggregateRoot<string>, IAuditable
{
    /// <summary>How long a text that no story uses is kept.</summary>
    public static readonly TimeSpan KeptUnused = TimeSpan.FromDays(90);

    private AuditInfo _audit;

    private KeptText(string id, IReadOnlyList<WrittenText>? texts, DateTimeOffset lastUsedAt)
    {
        Id = id;
        Texts = texts;
        LastUsedAt = lastUsedAt;
    }

    /// <summary>
    /// Gets the hash of the facts, the prompt's version and the model.
    /// </summary>
    public string Id { get; }

    /// <summary>
    /// Gets the one text of a story, or what the model noticed in a year, which can be nothing. It is
    /// <see langword="null"/> when this version of the app can't read it.
    /// </summary>
    public IReadOnlyList<WrittenText>? Texts { get; }

    /// <summary>
    /// Gets when it was written, or when a run last found it in a year's result.
    /// </summary>
    public DateTimeOffset LastUsedAt { get; private set; }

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
    /// Keeps what the model wrote.
    /// </summary>
    /// <param name="hash">The hash of the facts, the prompt's version and the model.</param>
    /// <param name="texts">The texts.</param>
    /// <param name="at">When they were written.</param>
    public static KeptText Of(string hash, IReadOnlyList<WrittenText> texts, DateTimeOffset at) => new(hash, texts, at);

    /// <inheritdoc />
    public void Audit(IAuditStampFactory factory, AuditOperation operation) =>
        _audit = _audit.Apply(factory.CreateStamp(), operation);
}
