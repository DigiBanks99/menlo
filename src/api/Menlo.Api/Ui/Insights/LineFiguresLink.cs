using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Api.Ui.Insights;

/// <summary>
/// The address of a line over the years, and the way back from it.
/// </summary>
internal static class LineFiguresLink
{
    /// <summary>What the address of a line starts with.</summary>
    public const string Path = $"{InsightsQuery.Path}/lines";

    private const string From = "from";

    /// <summary>The address of a line.</summary>
    /// <param name="line">The line of any year.</param>
    /// <param name="back">Where its way back goes.</param>
    public static string To(LineId line, string back) => $"{Path}/{line.Value}?{From}={Uri.EscapeDataString(back)}";

    /// <summary>Reads the way back. It only goes to Insights, whatever the address says.</summary>
    /// <param name="request">The request.</param>
    public static string BackFrom(HttpRequest request) =>
        request.Query[From].ToString() is var back && back.StartsWith($"{InsightsQuery.Path}?", StringComparison.Ordinal)
            ? back
            : InsightsQuery.Path;
}
