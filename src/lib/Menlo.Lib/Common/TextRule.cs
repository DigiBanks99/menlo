using System.Diagnostics.CodeAnalysis;

namespace Menlo.Lib.Common;

/// <summary>
/// The one rule for a required piece of text: spaces around it are trimmed, and what is left must not be blank or
/// longer than a maximum.
/// </summary>
public static class TextRule
{
    /// <summary>
    /// Trims <paramref name="value"/> and checks the result is not blank and at most <paramref name="maxLength"/> long.
    /// </summary>
    /// <param name="value">The text as given.</param>
    /// <param name="maxLength">The longest the trimmed text may be.</param>
    /// <param name="trimmed">The trimmed text when it passes, otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the trimmed text is not blank and within the maximum.</returns>
    public static bool TryTrim(string? value, int maxLength, [NotNullWhen(true)] out string? trimmed)
    {
        string? candidate = value?.Trim();
        if (string.IsNullOrEmpty(candidate) || candidate.Length > maxLength)
        {
            trimmed = null;
            return false;
        }

        trimmed = candidate;
        return true;
    }
}
