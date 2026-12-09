using ModelContextProtocol;
using System.Globalization;

namespace Menlo.Api.Mcp;

/// <summary>
/// Reads an amount a tool is given as a decimal string in rands, so no amount passes through a binary float.
/// </summary>
public static class AmountParser
{
    /// <summary>Parses an amount with at most two decimal places that isn't below zero.</summary>
    /// <param name="text">The amount, such as <c>"2200.50"</c>.</param>
    /// <returns>The amount.</returns>
    /// <exception cref="McpException">The text isn't a number, is negative, or has more than two decimal places.</exception>
    public static decimal Parse(string? text) => Parse(text, allowSign: false);

    /// <summary>Parses an amount with at most two decimal places that may be negative, as a fall in an amount is.</summary>
    /// <param name="text">The amount, such as <c>"-150.00"</c>.</param>
    /// <returns>The amount.</returns>
    /// <exception cref="McpException">The text isn't a number, or has more than two decimal places.</exception>
    public static decimal ParseSigned(string? text) => Parse(text, allowSign: true);

    private static decimal Parse(string? text, bool allowSign)
    {
        NumberStyles styles = allowSign ? NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign : NumberStyles.AllowDecimalPoint;
        if (!decimal.TryParse(text, styles, CultureInfo.InvariantCulture, out decimal amount))
        {
            throw new McpException($"'{text}' isn't an amount. Use a decimal string in rands, such as \"2200.00\", with {(allowSign ? "a minus sign only for a fall, " : "no sign, ")}no spaces and no thousands separators.");
        }

        if (decimal.Round(amount, 2) != amount)
        {
            throw new McpException($"'{text}' has more than two decimal places. Amounts are in rands and cents.");
        }

        return amount;
    }
}
