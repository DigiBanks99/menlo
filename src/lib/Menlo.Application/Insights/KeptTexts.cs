using Menlo.Lib.Insights;
using Menlo.Lib.Insights.Entities;
using Microsoft.EntityFrameworkCore;

namespace Menlo.Application.Insights;

/// <summary>
/// The texts of the model, by the hash of what they were written from.
/// </summary>
/// <param name="context">Where they are kept.</param>
public sealed class KeptTexts(IInsightsContext context)
{
    /// <summary>
    /// Reads what the model wrote from some facts.
    /// </summary>
    /// <param name="hash">The hash of the facts, the prompt's version and the model.</param>
    /// <param name="cancellationToken">A token to cancel the read.</param>
    /// <returns>The texts, or <see langword="null"/> when it didn't write any yet or they can't be read.</returns>
    public async Task<IReadOnlyList<WrittenText>?> FindAsync(string hash, CancellationToken cancellationToken) =>
        (await context.KeptTexts.AsNoTracking().SingleOrDefaultAsync(text => text.Id == hash, cancellationToken))?.Texts;

    /// <summary>
    /// Keeps what the model wrote, in the place of texts that can't be read.
    /// </summary>
    /// <param name="hash">The hash of the facts, the prompt's version and the model.</param>
    /// <param name="texts">The texts.</param>
    /// <param name="at">When they were written.</param>
    /// <param name="cancellationToken">A token to cancel it.</param>
    public async Task KeepAsync(string hash, IReadOnlyList<WrittenText> texts, DateTimeOffset at, CancellationToken cancellationToken)
    {
        await context.KeptTexts.Where(text => text.Id == hash).ExecuteDeleteAsync(cancellationToken);
        context.KeptTexts.Add(KeptText.Of(hash, texts, at));
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Marks the texts that are in a year's result as used, and removes those that no story used for
    /// <see cref="KeptText.KeptUnused"/>.
    /// </summary>
    /// <param name="at">The time now.</param>
    /// <param name="cancellationToken">A token to cancel it.</param>
    public async Task CleanUpAsync(DateTimeOffset at, CancellationToken cancellationToken)
    {
        List<YearInsights> years = await context.YearInsights.AsNoTracking().ToListAsync(cancellationToken);
        List<string> used = [.. years.SelectMany(year => year.Result?.Stories ?? []).Select(story => story.TextHash).OfType<string>().Distinct()];
        DateTimeOffset longAgo = at - KeptText.KeptUnused;

        await context.KeptTexts
            .Where(text => used.Contains(text.Id))
            .ExecuteUpdateAsync(text => text.SetProperty(kept => kept.LastUsedAt, at), cancellationToken);
        await context.KeptTexts.Where(text => text.LastUsedAt < longAgo).ExecuteDeleteAsync(cancellationToken);
    }
}
