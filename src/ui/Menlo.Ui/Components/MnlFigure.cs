namespace Menlo.Ui.Components;

/// <summary>
/// One row of a <c>MnlFigureList</c>.
/// </summary>
/// <param name="Name">What the figure is for.</param>
/// <param name="Amount">The figure, already formatted.</param>
/// <param name="Tone">The status that colours this amount. Null follows the list.</param>
public sealed record MnlFigure(string Name, string Amount, MnlTone? Tone = null);
