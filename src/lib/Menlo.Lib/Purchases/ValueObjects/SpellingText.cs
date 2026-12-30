namespace Menlo.Lib.Purchases.ValueObjects;

/// <summary>
/// What a shop prints for a product, without its size, in capitals and with one space between words. Two items with the same
/// one at the same shop are the same product.
/// </summary>
public sealed record SpellingText
{
    private SpellingText(string value) => Value = value;

    /// <summary>Gets the text.</summary>
    public string Value { get; }

    /// <summary>
    /// Takes the sizes out of an item's text. When no letter or digit would be left, the whole text counts.
    /// </summary>
    /// <param name="text">The text, as it was printed.</param>
    public static SpellingText Of(string text)
    {
        string without = ItemSize.Without(text);

        return new SpellingText(Tidy(without.Any(char.IsLetterOrDigit) ? without : text));
    }

    /// <summary>Takes back a text that was stored.</summary>
    /// <param name="value">The text.</param>
    public static SpellingText FromStored(string value) => new(value);

    /// <inheritdoc />
    public override string ToString() => Value;

    private static string Tidy(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
}
