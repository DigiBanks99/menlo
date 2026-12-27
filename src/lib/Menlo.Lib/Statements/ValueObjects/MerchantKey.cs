using System.Text;

namespace Menlo.Lib.Statements.ValueObjects;

/// <summary>
/// What tells one merchant from another in a description: its letters in lower case, without digits and punctuation, and
/// with one space between words. Two descriptions with the same key are the same merchant.
/// </summary>
public sealed record MerchantKey
{
    private MerchantKey(string value) => Value = value;

    /// <summary>Gets the key.</summary>
    public string Value { get; }

    /// <summary>Gets whether the description had no letters, so it names no merchant.</summary>
    public bool IsEmpty => Value.Length == 0;

    /// <summary>Makes the key of a description.</summary>
    /// <param name="description">A row's description, or a payment's note.</param>
    public static MerchantKey Of(string description)
    {
        StringBuilder key = new(description.Length);
        foreach (char character in description)
        {
            if (char.IsLetter(character))
            {
                key.Append(char.ToLowerInvariant(character));
            }
            else if (char.IsWhiteSpace(character) && key.Length > 0 && key[^1] != ' ')
            {
                key.Append(' ');
            }
        }

        return new MerchantKey(key.ToString().TrimEnd());
    }

    /// <summary>Takes back a key that was stored.</summary>
    /// <param name="value">The key.</param>
    public static MerchantKey FromStored(string value) => new(value);

    /// <inheritdoc />
    public override string ToString() => Value;
}
