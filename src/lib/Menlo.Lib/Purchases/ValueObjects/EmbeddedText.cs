namespace Menlo.Lib.Purchases.ValueObjects;

/// <summary>
/// The texts whose meaning is compared, written the way EmbeddingGemma was trained to read a question and what it is looked
/// up in. They are in small letters, because the model reads capitals badly.
/// </summary>
/// <remarks>Vectors are kept by this text, so with another way of writing it they are made again.</remarks>
public static class EmbeddedText
{
    /// <summary>The text of an item, which is what is looked up.</summary>
    /// <param name="text">The item's text, as it was printed.</param>
    public static string OfItem(string text) => $"task: search result | query: {Lower(ComparedText.Of(SpellingText.Of(text)))}";

    /// <summary>The text of a product, which is what can be found.</summary>
    /// <param name="text">Its name, or the compared text of one of its spellings.</param>
    public static string OfProduct(string text) => $"title: none | text: {Lower(text)}";

    private static string Lower(string text) => text.ToLowerInvariant();
}
