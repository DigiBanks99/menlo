namespace Menlo.Ui.Components;

/// <summary>
/// One of the things that a panel shows one at a time, as <c>MnlStepMarks</c> and <c>MnlStepList</c> link to it.
/// </summary>
/// <param name="Title">What it is called.</param>
/// <param name="Tone">Its status, as a colour.</param>
/// <param name="Icon">What kind of thing it is.</param>
/// <param name="Href">The address that opens it.</param>
public sealed record MnlStep(string Title, MnlTone Tone, MnlIconName Icon, string Href);
