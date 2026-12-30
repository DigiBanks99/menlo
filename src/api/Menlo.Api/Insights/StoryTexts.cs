using Menlo.AI.Interfaces;
using Menlo.Application.Insights;
using Menlo.Lib.Insights;
using Microsoft.Extensions.Options;

namespace Menlo.Api.Insights;

/// <summary>
/// A year's result with the texts of the model in it.
/// </summary>
/// <param name="Result">The result. A story without a text of the model has its simple sentences.</param>
/// <param name="IsComplete">Whether the model answered every time. When it didn't, the year is due again the next night.</param>
public sealed record WrittenYear(YearResult Result, bool IsComplete);

/// <summary>
/// Has the model write the stories of one run, one call at a time, and shows only what passes the check. The rules never
/// wait for it: once it failed a few times in a row it isn't asked again in this run. Only counts are logged, because the
/// facts and the texts are private.
/// </summary>
public sealed class StoryTexts(IStoryWriter writer, KeptTexts kept, IOptions<InsightsOptions> options, TimeProvider time, ILogger<StoryTexts> logger)
{
    /// <summary>After how many calls in a row without an answer the model counts as down.</summary>
    public const int FailuresInARow = 3;

    private readonly Dictionary<StoryRefusalReason, int> _refused = [];
    private int _written;
    private int _reused;
    private int _simple;
    private int _unanswered;
    private int _failedInARow;

    /// <summary>
    /// Gets who writes the stories, or <see langword="null"/> while that is off.
    /// </summary>
    public StoryAuthor? Author => options.Value.Stories ? writer.Author : null;

    /// <summary>
    /// Puts the model's texts in the place of the simple sentences of a year, and adds what it noticed when it is the
    /// current year.
    /// </summary>
    /// <param name="history">The household's history.</param>
    /// <param name="result">What the rules worked out.</param>
    /// <param name="cancellationToken">A token to stop. The texts that are done by then are kept.</param>
    public async Task<WrittenYear> WriteAsync(HouseholdHistory history, YearResult result, CancellationToken cancellationToken)
    {
        if (Author is not { } author)
        {
            return new WrittenYear(result, IsComplete: true);
        }

        int unansweredBefore = _unanswered;
        YearFacts facts = new(history, result);
        List<Story> stories = [];
        foreach (Story story in result.Stories)
        {
            StoryFacts about = facts.Of(story);
            string hash = about.HashFor(author);
            WrittenText? text = await StoryAsync(about, hash, cancellationToken);
            _simple += text is null ? 1 : 0;
            stories.Add(text is null ? story : story with { Text = story.Text.With(text), TextHash = hash });
        }

        if (result.Verdict.Year == history.CurrentMonth.Year && result.Stories.Count > 1)
        {
            stories.AddRange(await NoticedAsync(facts, author, cancellationToken));
        }

        return new WrittenYear(result with { Stories = stories }, IsComplete: _unanswered == unansweredBefore);
    }

    /// <summary>
    /// Logs how the texts of the run went, in counts.
    /// </summary>
    public void LogCounts()
    {
        if (Author is not null)
        {
            string reasons = string.Join(", ", _refused.OrderByDescending(reason => reason.Value).Select(reason => $"{reason.Key} {reason.Value}"));
            logger.TextsEnded(_written, _reused, _simple, _refused.Values.Sum(), reasons.Length == 0 ? "none" : reasons, _unanswered);
        }
    }

    private async Task<WrittenText?> StoryAsync(StoryFacts facts, string hash, CancellationToken cancellationToken)
    {
        if (await kept.FindAsync(hash, cancellationToken) is [var found, ..])
        {
            _reused++;
            return found;
        }

        // Two tries: the second one knows what was wrong with the first
        RefusedText? refused = null;
        for (int tries = 0; tries < 2; tries++)
        {
            RefusedText? before = refused;
            (bool isAnswered, WrittenText? text) = await AskAsync(() => writer.WriteAsync(facts, before, cancellationToken), cancellationToken);
            if (!isAnswered)
            {
                return null;
            }

            StoryRefusal? refusal = text is null
                ? new StoryRefusal(StoryRefusalReason.Unreadable, "It isn't the JSON that was asked for.")
                : StoryCheck.Check(text, facts);
            if (refusal is null)
            {
                _written++;
                await kept.KeepAsync(hash, [text!], time.GetUtcNow(), cancellationToken);
                return text;
            }

            Count(refusal);
            refused = new RefusedText(text, refusal);
        }

        return null;
    }

    private async Task<IEnumerable<Story>> NoticedAsync(YearFacts facts, StoryAuthor author, CancellationToken cancellationToken)
    {
        IReadOnlyList<NoticedFact> offered = facts.ToConnect();
        string hash = StoryFacts.HashFor(offered, facts.Year, author);
        IReadOnlyList<WrittenText>? texts = await kept.FindAsync(hash, cancellationToken);
        if (texts is not null)
        {
            _reused += texts.Count;
        }
        else
        {
            (bool isAnswered, IReadOnlyList<WrittenText>? found) = await AskAsync(() => writer.NoticeAsync(offered, facts.Year, cancellationToken), cancellationToken);
            if (!isAnswered)
            {
                return [];
            }

            if (found is null)
            {
                Count(new StoryRefusal(StoryRefusalReason.Unreadable, string.Empty));
            }

            texts = [.. (found ?? []).Where(text => Accepts(text, offered, facts.Year))];
            _written += texts.Count;
            await kept.KeepAsync(hash, texts, time.GetUtcNow(), cancellationToken);
        }

        // Two texts about the same stories are one insight, which is put away once
        return texts.Select(text => Noticed.ToStory(text, offered, hash)).DistinctBy(story => story.Key);
    }

    private bool Accepts(WrittenText text, IReadOnlyList<NoticedFact> offered, StoryFacts year)
    {
        StoryRefusal? refusal = Noticed.Check(text, offered, year);
        if (refusal is not null)
        {
            Count(refusal);
        }

        return refusal is null;
    }

    // Whatever goes wrong with the model, the rules' sentences are there. Only a run that has to stop is stopped by it
    private async Task<(bool IsAnswered, T? Answer)> AskAsync<T>(Func<Task<T?>> ask, CancellationToken cancellationToken)
        where T : class
    {
        if (_failedInARow >= FailuresInARow)
        {
            _unanswered++;
            return (false, null);
        }

        try
        {
            T? answer = await ask();
            _failedInARow = 0;
            return (true, answer);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            _unanswered++;
            _failedInARow++;
            logger.NoAnswer(exception.GetType().Name);
            return (false, null);
        }
    }

    private void Count(StoryRefusal refusal) => _refused[refusal.Reason] = _refused.GetValueOrDefault(refusal.Reason) + 1;
}

internal static partial class StoryTextsLog
{
    [LoggerMessage(
        LogLevel.Information,
        "The model's texts for Insights: {Written} written, {Reused} kept from before, {Simple} stories left in simple sentences, {Refused} refused ({Reasons}) and {Unanswered} texts without an answer.")]
    public static partial void TextsEnded(this ILogger logger, int written, int reused, int simple, int refused, string reasons, int unanswered);

    [LoggerMessage(LogLevel.Warning, "The model didn't write a text for Insights: {Problem}.")]
    public static partial void NoAnswer(this ILogger logger, string problem);
}
