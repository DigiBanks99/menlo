namespace Menlo.Ui.Components;

/// <summary>
/// One choice in a <see cref="MnlSegmented"/>.
/// </summary>
/// <param name="Value">Identifies the choice.</param>
/// <param name="Label">The text shown.</param>
/// <param name="Href">Where the choice links to.</param>
/// <param name="Dot">The colour of a dot before the label, or <see langword="null"/> for none.</param>
/// <param name="DotLabel">What the dot means, for screen readers.</param>
public sealed record MnlSegment(string Value, string Label, string Href, MnlTone? Dot = null, string? DotLabel = null);
