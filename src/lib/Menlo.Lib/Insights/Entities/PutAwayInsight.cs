using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Enums;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Insights.ValueObjects;

namespace Menlo.Lib.Insights.Entities;

/// <summary>
/// A story of a year that a member put away for the whole household. It stays away until it matters clearly more than it
/// did then. Bringing it back deletes this.
/// </summary>
public sealed class PutAwayInsight : IAggregateRoot<PutAwayInsightId>, IAuditable
{
    private AuditInfo _audit;

    private PutAwayInsight(PutAwayInsightId id, int year, string key, decimal effect)
    {
        Id = id;
        Year = year;
        Key = key;
        Effect = effect;
    }

    /// <summary>
    /// Gets the unique identifier.
    /// </summary>
    public PutAwayInsightId Id { get; }

    /// <summary>
    /// Gets the calendar year the story is of. The same story of another year isn't away.
    /// </summary>
    public int Year { get; }

    /// <summary>
    /// Gets the story's key.
    /// </summary>
    public string Key { get; }

    /// <summary>
    /// Gets the story's effect in rand when it was put away.
    /// </summary>
    public decimal Effect { get; private set; }

    /// <summary>
    /// Gets who put it away last.
    /// </summary>
    public UserId? PutAwayBy => ModifiedBy ?? CreatedBy;

    /// <summary>
    /// Gets when it was put away last.
    /// </summary>
    public DateTimeOffset? PutAwayAt => ModifiedAt ?? CreatedAt;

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
    /// Whether a story can be put away. What goes well can't.
    /// </summary>
    /// <param name="story">The story.</param>
    public static bool IsFor(Story story) => story.Tab != StoryTab.GoingWell;

    /// <summary>
    /// Puts a story away.
    /// </summary>
    /// <param name="year">The calendar year it is of.</param>
    /// <param name="story">The story.</param>
    /// <exception cref="ArgumentException">The story can't be put away.</exception>
    public static PutAwayInsight Of(int year, Story story) => IsFor(story)
        ? new(PutAwayInsightId.NewId(), year, story.Key, story.Effect)
        : throw new ArgumentException("What goes well can't be put away.", nameof(story));

    /// <summary>
    /// Whether this keeps a story away: the same one, of the same year, with an effect that hasn't grown much since.
    /// </summary>
    /// <param name="year">The calendar year the story is of.</param>
    /// <param name="story">The story.</param>
    public bool Hides(int year, Story story) =>
        year == Year && story.Key == Key && IsFor(story) && story.Effect <= Effect * InsightRules.PutAwayGrowth;

    /// <summary>
    /// Puts the story away again after it came back by itself.
    /// </summary>
    /// <param name="effect">Its effect in rand now.</param>
    public void PutAwayAgain(decimal effect) => Effect = effect;

    /// <inheritdoc />
    public void Audit(IAuditStampFactory factory, AuditOperation operation) =>
        _audit = _audit.Apply(factory.CreateStamp(), operation);
}
