namespace Menlo.Lib.Purchases.ValueObjects;

/// <summary>
/// The part of a text that is compared to find how alike two spellings are: without its size and without the shop's prefix.
/// </summary>
public static class ComparedText
{
    // The brands and short names that shops print before a product. Spellings are stored with their compared text, so a
    // change here needs a migration that works those out again
    private static readonly HashSet<string> Prefixes =
        ["PNP", "CHK", "CHKRS", "SPAR", "WW", "CLK", "DC", "MRP", "PEP", "BW", "GM", "MKR", "MDS"];

    /// <summary>
    /// Takes the shop's prefix off a text. It stays when no letter or digit would be left.
    /// </summary>
    /// <param name="text">The text without its size.</param>
    public static string Of(SpellingText text)
    {
        string whole = text.Value;
        int space = whole.IndexOf(' ');

        return space > 0 && Prefixes.Contains(whole[..space]) && whole[space..].Any(char.IsLetterOrDigit) ? whole[(space + 1)..] : whole;
    }
}
