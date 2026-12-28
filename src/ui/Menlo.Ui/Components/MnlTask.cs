namespace Menlo.Ui.Components;

/// <summary>
/// One task in a <c>MnlTaskPanel</c>.
/// </summary>
/// <param name="Id">What the page knows the task by. The panel only hands it back to the buttons template.</param>
/// <param name="Tone">How pressing it is, as a colour: Error, Warning or Neutral.</param>
/// <param name="Level">The same in words, such as "Problem".</param>
/// <param name="Icon">The kind of task.</param>
/// <param name="Title">What there is to do.</param>
/// <param name="Text">One line on why, or on what it means.</param>
public sealed record MnlTask(string Id, MnlTone Tone, string Level, MnlIconName Icon, string Title, string Text);
