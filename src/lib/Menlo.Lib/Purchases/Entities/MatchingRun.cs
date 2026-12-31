namespace Menlo.Lib.Purchases.Entities;

/// <summary>
/// What the matches of the searches were made with. There is at most one. When it isn't the same any more, Menlo looks again
/// at every item that no member answered.
/// </summary>
public sealed class MatchingRun
{
    /// <summary>The ID of the only one.</summary>
    public const int OnlyId = 1;

    private MatchingRun(int id, string model, double minSpellingScore, int ruleVersion)
    {
        Id = id;
        Model = model;
        MinSpellingScore = minSpellingScore;
        RuleVersion = ruleVersion;
    }

    /// <summary>Gets the ID, which is always <see cref="OnlyId"/>.</summary>
    public int Id { get; }

    /// <summary>Gets the name of the model that the search by meaning used.</summary>
    public string Model { get; private set; }

    /// <summary>Gets how close the spelling had to be.</summary>
    public double MinSpellingScore { get; private set; }

    /// <summary>Gets the <see cref="SearchRule.Version"/>.</summary>
    public int RuleVersion { get; private set; }

    /// <summary>
    /// Describes a run with the rule of this version of Menlo.
    /// </summary>
    /// <param name="model">The name of the model.</param>
    /// <param name="minSpellingScore">How close the spelling must be.</param>
    public static MatchingRun With(string model, double minSpellingScore) => new(OnlyId, model, minSpellingScore, SearchRule.Version);

    /// <summary>Whether another run would find the same.</summary>
    /// <param name="other">The other run.</param>
    public bool IsLike(MatchingRun other) =>
        Model == other.Model && MinSpellingScore.Equals(other.MinSpellingScore) && RuleVersion == other.RuleVersion;

    /// <summary>Takes over what a later run used.</summary>
    /// <param name="later">The later run.</param>
    public void ReplaceWith(MatchingRun later)
    {
        Model = later.Model;
        MinSpellingScore = later.MinSpellingScore;
        RuleVersion = later.RuleVersion;
    }
}
