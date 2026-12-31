namespace Menlo.Api.Purchases;

/// <summary>
/// Settings for matching purchased items.
/// </summary>
public sealed class ItemMatchingOptions
{
    public const string SectionName = "Menlo:Purchases";

    /// <summary>
    /// How close the spelling must be, from 0 to 1, before Menlo gives an item the product that both searches put first.
    /// </summary>
    public double MinSpellingScore { get; init; } = 0.5;
}
