using Menlo.AI.Interfaces;
using Menlo.Application.Insights;
using Menlo.Lib.Insights;
using Microsoft.Extensions.Logging;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Menlo.DemoHousehold;

/// <summary>
/// One line of the file: what the model made of a story, or of the call that looks for something new.
/// </summary>
/// <param name="Hash">The hash of the facts and of who wrote it.</param>
/// <param name="Round">Which time it was written, from 1.</param>
/// <param name="Year">The year the story is in.</param>
/// <param name="Story">The story's key, or <see cref="Noticed"/>.</param>
/// <param name="Facts">The facts the model got.</param>
/// <param name="Tries">What it wrote, with the result of the check. For a story the last one counts.</param>
/// <param name="Seconds">How long the model took.</param>
public sealed record StoryLine(string Hash, int Round, int Year, string Story, IReadOnlyList<string> Facts, IReadOnlyList<StoryTry> Tries, double Seconds)
{
    /// <summary>What <see cref="Story"/> is for the call that looks for something new.</summary>
    public const string Noticed = "noticed";
}

/// <summary>
/// Has the model write the stories of the household in the database, as a run of Insights does, and saves each in a file as
/// soon as it is there. Started again with the same file, it goes on with what isn't in it yet.
/// </summary>
/// <param name="households">Reads the household.</param>
/// <param name="rates">Reads its inflation.</param>
/// <param name="writer">Writes the stories.</param>
/// <param name="time">Times each text.</param>
/// <param name="logger">Logs how far it is.</param>
public sealed class StoriesToFile(HouseholdHistoryQuery households, IInflationRates rates, IStoryWriter writer, TimeProvider time, ILogger<StoriesToFile> logger)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>
    /// Writes every story that isn't in the file yet.
    /// </summary>
    /// <param name="file">The file, with a line of JSON for each story.</param>
    /// <param name="times">How often each story is written.</param>
    /// <param name="onlyYear">The only year to write, or <see langword="null"/> for every year.</param>
    /// <param name="cancellationToken">A token to stop. What is done by then is in the file.</param>
    public async Task WriteAsync(string file, int times, int? onlyYear, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);

        HashSet<(string Hash, int Round)> done = [.. (await ReadAsync(file, cancellationToken)).Select(line => (line.Hash, line.Round))];
        List<Asked> asked = await AskedAsync(onlyYear, cancellationToken);
        for (int round = 1; round <= times; round++)
        {
            foreach (Asked story in asked.Where(story => done.Add((story.Hash, round))))
            {
                long start = time.GetTimestamp();
                IReadOnlyList<StoryTry> tries = await story.WriteAsync(cancellationToken);
                double seconds = Math.Round(time.GetElapsedTime(start).TotalSeconds, 1);

                StoryLine line = new(story.Hash, round, story.Year, story.Key, story.Facts, tries, seconds);
                await File.AppendAllTextAsync(file, $"{JsonSerializer.Serialize(line, Json)}\n", CancellationToken.None);
                logger.StoryDone(round, story.Year, story.Key, seconds, tries.Count(one => one.Refusal is not null));
            }
        }
    }

    /// <summary>
    /// Reads the lines of a file. A last line that was cut off by a stop is taken out of it.
    /// </summary>
    /// <param name="file">The file, which doesn't have to exist.</param>
    /// <param name="cancellationToken">A token to cancel it.</param>
    public static async Task<IReadOnlyList<StoryLine>> ReadAsync(string file, CancellationToken cancellationToken)
    {
        if (!File.Exists(file))
        {
            return [];
        }

        string text = await File.ReadAllTextAsync(file, cancellationToken);
        string whole = text[..(text.LastIndexOf('\n') + 1)];
        if (whole.Length < text.Length)
        {
            await File.WriteAllTextAsync(file, whole, cancellationToken);
        }

        return [.. whole.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonSerializer.Deserialize<StoryLine>(line, Json)!)];
    }

    private async Task<List<Asked>> AskedAsync(int? onlyYear, CancellationToken cancellationToken)
    {
        HouseholdHistory history = await households.ReadAsync(cancellationToken);
        List<Asked> asked = [];
        foreach (HistoryYear year in history.CoveredYears.Where(year => onlyYear is null || year.Year == onlyYear).OrderByDescending(year => year.Year))
        {
            YearResult result = YearResult.Of(history, year, await rates.OnAsync(history.LastCoveredDay(year.Year), cancellationToken));
            YearFacts facts = new(history, result);
            foreach (Story story in result.Stories.Where(story => !story.IsOnPlan))
            {
                StoryFacts about = facts.Of(story);
                asked.Add(new Asked(about.HashFor(writer.Author), year.Year, story.Key, about.Facts, stop => StoryAsync(about, stop)));
            }

            if (year.Year == history.CurrentMonth.Year)
            {
                IReadOnlyList<NoticedFact> offered = facts.ToConnect();
                asked.Add(new Asked(
                    StoryFacts.HashFor(offered, facts.Year, writer.Author),
                    year.Year,
                    StoryLine.Noticed,
                    [.. facts.Year.Facts, .. offered.Select(fact => $"{fact.Key}: {string.Join(' ', fact.Facts.Facts)}")],
                    stop => NoticedAsync(offered, facts.Year, stop)));
            }
        }

        return asked;
    }

    private async Task<IReadOnlyList<StoryTry>> StoryAsync(StoryFacts facts, CancellationToken cancellationToken)
    {
        List<StoryTry> tries = [];
        do
        {
            tries.Add(await writer.TryAsync(facts, tries.LastOrDefault(), cancellationToken));
        }
        while (tries[^1].Refusal is not null && tries.Count < StoryTry.Most);

        return tries;
    }

    private async Task<IReadOnlyList<StoryTry>> NoticedAsync(IReadOnlyList<NoticedFact> offered, StoryFacts year, CancellationToken cancellationToken) =>
        await writer.NoticeAsync(offered, year, cancellationToken) is { } texts
            ? [.. texts.Select(text => new StoryTry(text, Noticed.Check(text, offered, year)))]
            : [new StoryTry(null, new StoryRefusal(StoryRefusalReason.Unreadable, "It isn't the JSON that was asked for."))];

    private sealed record Asked(string Hash, int Year, string Key, IReadOnlyList<string> Facts, Func<CancellationToken, Task<IReadOnlyList<StoryTry>>> WriteAsync);
}

internal static partial class StoriesToFileLog
{
    [LoggerMessage(LogLevel.Information, "Round {Round}, {Year}, {Story}: {Seconds} s, {Refused} refused.")]
    public static partial void StoryDone(this ILogger logger, int round, int year, string story, double seconds, int refused);
}
