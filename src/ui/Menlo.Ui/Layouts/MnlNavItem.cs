using Menlo.Ui.Components;
using Microsoft.AspNetCore.Components;

namespace Menlo.Ui.Layouts;

/// <summary>
/// One destination in the app's primary navigation.
/// </summary>
/// <param name="Label">The text shown.</param>
/// <param name="Href">The address. "/" matches only the home page; anything else also matches its sub-pages.</param>
/// <param name="Icon">The icon shown with the label.</param>
/// <param name="Badge">
/// What the item's badge shows, such as a count. The badge is a pill after the label that hides itself while it is empty.
/// </param>
/// <param name="BadgeAttributes">
/// Attributes for the badge's element, so the host can keep it up to date: for example the htmx attributes that swap
/// the badge's content when the server pushes a new count. A badge exists when this or <paramref name="Badge"/> is set.
/// </param>
/// <param name="Marker">
/// A second pill after the badge, for something the app did for you, such as a count of suggestions. It hides itself
/// while it is empty.
/// </param>
public sealed record MnlNavItem(
    string Label,
    string Href,
    MnlIconName Icon,
    RenderFragment? Badge = null,
    IReadOnlyDictionary<string, object>? BadgeAttributes = null,
    RenderFragment? Marker = null)
{
    /// <summary>
    /// Whether this item is the current section for the given request path.
    /// </summary>
    public bool IsCurrent(string path) =>
        Href == "/"
            ? path is "/" or ""
            : path.Equals(Href, StringComparison.OrdinalIgnoreCase)
              || path.StartsWith(Href + "/", StringComparison.OrdinalIgnoreCase);
}
