using System.Globalization;

namespace Menlo.Api.Ui.Insights;

/// <summary>
/// The state in the address of Insights.
/// </summary>
/// <param name="Year">The chosen year, or <see langword="null"/> for the one Insights opens on.</param>
public sealed record InsightsQuery(int? Year = null)
{
    /// <summary>The page's path.</summary>
    public const string Path = "/insights";

    /// <summary>Reads the address. Anything that isn't a number is no choice.</summary>
    public static InsightsQuery From(HttpRequest request) => new(
        int.TryParse(request.Query["year"], NumberStyles.None, CultureInfo.InvariantCulture, out int year) ? year : null);

    /// <summary>The page's address.</summary>
    public string Url() => Year is { } year ? $"{Path}?year={year.ToString(CultureInfo.InvariantCulture)}" : Path;
}

/// <summary>
/// The region of Insights, and how the links that change what it shows swap it.
/// </summary>
internal static class InsightsRegion
{
    /// <summary>The id of the region's element.</summary>
    public const string Id = "insights-region";

    private const string Selector = $"#{Id}";

    // What the id of each link in the year picker starts with
    private const string PickedYear = "insights-picked-";

    /// <summary>The attributes of a group of links within Insights, which gives each its own address.</summary>
    public static IReadOnlyDictionary<string, object> Swap { get; } = new Dictionary<string, object>
    {
        ["hx-target"] = Selector,
        ["hx-select"] = Selector,
        ["hx-swap"] = "outerHTML",
        ["hx-replace-url"] = "true",
        ["hx-sync"] = $"{Selector}:replace"
    };

    /// <summary>The attributes of a link in the year picker.</summary>
    public static IReadOnlyDictionary<string, object> Pick(InsightsYear year) => new Dictionary<string, object>(Swap)
    {
        ["hx-get"] = year.Url,
        ["id"] = PickedYear + year.Name,
        ["data-testid"] = "insights-year"
    };

    /// <summary>
    /// Whether a request comes from the year picker. The swap closes the picker's menu with the link that had focus in
    /// it, so its button takes focus then.
    /// </summary>
    public static bool IsPicked(HttpRequest request) =>
        request.Headers["HX-Trigger"].ToString().StartsWith(PickedYear, StringComparison.Ordinal);
}
