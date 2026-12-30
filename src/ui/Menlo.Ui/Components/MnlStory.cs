namespace Menlo.Ui.Components;

/// <summary>
/// One tab of a <c>MnlStoryPanel</c>.
/// </summary>
/// <param name="Key">What the tab's id ends with.</param>
/// <param name="Name">What is in it, such as "Worth thinking about".</param>
/// <param name="Count">How many stories it has.</param>
/// <param name="Icon">Its icon.</param>
/// <param name="Tone">Its colour, which its stories take too: Warning, Info or Success.</param>
/// <param name="Href">The address that opens it.</param>
public sealed record MnlStoryTab(string Key, string Name, int Count, MnlIconName Icon, MnlTone Tone, string Href);

/// <summary>
/// A story in a <c>MnlStoryPanel</c>: what happened, what it means and what to consider. Every amount is formatted.
/// </summary>
/// <param name="Icon">The kind of story.</param>
/// <param name="Title">The conclusion.</param>
/// <param name="Text">The figures behind it.</param>
public sealed record MnlStory(MnlIconName Icon, string Title, string Text)
{
    /// <summary>Gets its effect as a figure, or <see langword="null"/> to leave it out.</summary>
    public MnlFigure? Effect { get; init; }

    /// <summary>Gets what it is made of, or none.</summary>
    public IReadOnlyList<MnlStoryPart> Parts { get; init; } = [];

    /// <summary>Gets what it means, or <see langword="null"/> to leave it out.</summary>
    public string? Meaning { get; init; }

    /// <summary>Gets what could be behind it, or none. They are guesses, so they have a heading of their own.</summary>
    public IReadOnlyList<string> PossibleReasons { get; init; } = [];

    /// <summary>Gets a small label that says where it comes from, or <see langword="null"/> for none.</summary>
    public string? Label { get; init; }

    /// <summary>Gets what else belongs to it, each in sentences, or none.</summary>
    public IReadOnlyList<string> Others { get; init; } = [];

    /// <summary>Gets what to consider, each with what that brings, or none.</summary>
    public IReadOnlyList<MnlFigure> Options { get; init; } = [];

    /// <summary>Gets what the page knows it by, for its buttons, or an empty text for a story without any.</summary>
    public string Key { get; init; } = string.Empty;

    /// <summary>Gets where to read more about it, or <see langword="null"/> for nowhere.</summary>
    public MnlStoryLink? Link { get; init; }

    /// <summary>Gets the page that says more, shown as a button on the open story and as a link on its title in the list, or
    /// <see langword="null"/> for none.</summary>
    public MnlStoryLink? More { get; init; }
}

/// <summary>
/// A link in a story.
/// </summary>
/// <param name="Text">What it says.</param>
/// <param name="Href">Its address.</param>
public sealed record MnlStoryLink(string Text, string Href);

/// <summary>
/// A part that a story is made of, shown as a bar.
/// </summary>
/// <param name="Name">What it is.</param>
/// <param name="Amount">How much it is, formatted.</param>
/// <param name="Share">The length of its bar, from 0 to 100, where 100 is the largest part.</param>
public sealed record MnlStoryPart(string Name, string Amount, decimal Share);
