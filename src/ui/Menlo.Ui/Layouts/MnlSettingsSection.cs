namespace Menlo.Ui.Layouts;

/// <summary>
/// One section of a settings page.
/// </summary>
/// <param name="Label">The text shown.</param>
/// <param name="Href">The section's address. It also matches the addresses under it.</param>
public sealed record MnlSettingsSection(string Label, string Href)
{
    /// <summary>
    /// Whether this section is open at the given request path.
    /// </summary>
    public bool IsCurrent(string path) =>
        path.Equals(Href, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(Href + "/", StringComparison.OrdinalIgnoreCase);
}
