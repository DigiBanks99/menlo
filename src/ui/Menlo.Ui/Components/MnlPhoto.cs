namespace Menlo.Ui.Components;

/// <summary>
/// One picture in an <see cref="MnlPhotos"/>.
/// </summary>
/// <param name="Src">Where the picture is served from.</param>
/// <param name="Alt">What the picture shows, for people who can't see it.</param>
public sealed record MnlPhoto(string Src, string Alt);
