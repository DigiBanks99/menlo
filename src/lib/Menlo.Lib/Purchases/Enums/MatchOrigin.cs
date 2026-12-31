namespace Menlo.Lib.Purchases.Enums;

/// <summary>
/// Where an item's product comes from.
/// </summary>
public enum MatchOrigin
{
    /// <summary>Menlo knew the text at that shop already.</summary>
    KnownSpelling = 1,

    /// <summary>A member said what the text is while the item was unsorted.</summary>
    Answer = 2,

    /// <summary>A member set it for that one item.</summary>
    ByHand = 3,

    /// <summary>The search by spelling and the search by meaning both put it first.</summary>
    Searches = 4
}
