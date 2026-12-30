using Menlo.Api.Ui.Shared;
using Menlo.Lib.Insights;
using System.Globalization;

namespace Menlo.Api.Ui.Insights;

/// <summary>
/// The state in the address of Insights.
/// </summary>
/// <param name="Year">The chosen year, or <see langword="null"/> for the one Insights opens on.</param>
/// <param name="Tab">The chosen tab, or <see langword="null"/> for the first one that has something.</param>
/// <param name="Item">The position of the open story, from 1.</param>
/// <param name="All">Whether every story of the tab is listed.</param>
public sealed record InsightsQuery(int? Year = null, StoryTab? Tab = null, int Item = 1, bool All = false)
{
    /// <summary>The page's path.</summary>
    public const string Path = "/insights";

    private static readonly IReadOnlyDictionary<StoryTab, string> Tabs = new Dictionary<StoryTab, string>
    {
        [StoryTab.WorthThinkingAbout] = "thinking",
        [StoryTab.KeepAnEyeOnIt] = "watching",
        [StoryTab.GoingWell] = "well"
    };

    /// <summary>Reads the address. Anything it doesn't know is no choice.</summary>
    public static InsightsQuery From(HttpRequest request) => new(
        Number(request.Query["year"]),
        Tabs.Where(tab => tab.Value == request.Query["tab"]).Select(tab => (StoryTab?)tab.Key).SingleOrDefault(),
        Number(request.Query["item"]) ?? 1,
        request.Query["all"] == "true");

    /// <summary>What a tab is called in the address.</summary>
    /// <param name="tab">The tab.</param>
    public static string KeyOf(StoryTab tab) => Tabs[tab];

    /// <summary>The page's address. What is as the page opens is left out.</summary>
    public string Url() => Address(Path, Year is { } year ? [$"year={Text(year)}"] : []);

    /// <summary>The address that puts a story of the year away, and answers with the panel in this state.</summary>
    public string PutAwayUrl() => Address($"{Path}/{Text(Year.GetValueOrDefault())}/put-away", []);

    /// <summary>The address that brings a story of the year back, and answers with the panel in this state.</summary>
    public string BringBackUrl() => Address($"{Path}/{Text(Year.GetValueOrDefault())}/bring-back", []);

    private string Address(string path, List<string> parts)
    {
        if (Tab is { } tab)
        {
            parts.Add($"tab={KeyOf(tab)}");
        }

        if (Item > 1)
        {
            parts.Add($"item={Text(Item)}");
        }

        if (All)
        {
            parts.Add("all=true");
        }

        return parts.Count == 0 ? path : $"{path}?{string.Join('&', parts)}";
    }

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);

    private static int? Number(string? text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : null;
}

/// <summary>
/// The region of Insights, and how the links that change what it shows swap it.
/// </summary>
internal static class InsightsRegion
{
    /// <summary>The id of the region's element.</summary>
    public const string Id = "insights-region";

    /// <summary>The id of the element with the stories, which their links swap on its own.</summary>
    public const string StoriesId = "insights-stories";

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

    /// <summary>The attributes of a link within the stories.</summary>
    /// <param name="url">The link's address.</param>
    public static IReadOnlyDictionary<string, object> GoTo(string url) => new Dictionary<string, object>(Swap)
    {
        ["hx-get"] = url,
        ["hx-target"] = $"#{StoriesId}",
        ["hx-select"] = $"#{StoriesId}"
    };

    /// <summary>The attributes of a form that puts a story away or brings it back, or of a button that does.</summary>
    /// <param name="action">The form's address.</param>
    public static IReadOnlyDictionary<string, object> Send(string action) => new Dictionary<string, object>
    {
        ["hx-post"] = action,
        ["hx-target"] = $"#{StoriesId}",
        ["hx-swap"] = "outerHTML",
        ["hx-sync"] = $"{Selector}:replace"
    };

    /// <summary>
    /// What loads the region again when a run ended, at the address the page has by then. It waits for what the member is
    /// doing, since an answer that replaced the link they pressed would lose the press.
    /// </summary>
    public static IReadOnlyDictionary<string, object> Reload { get; } = new Dictionary<string, object>
    {
        ["hx-get"] = string.Empty,
        ["hx-trigger"] = $"{UiEvents.InsightsWorkedOut} from:body",
        ["hx-target"] = "this",
        ["hx-select"] = Selector,
        ["hx-swap"] = "outerHTML",
        ["hx-sync"] = "this:queue last"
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
