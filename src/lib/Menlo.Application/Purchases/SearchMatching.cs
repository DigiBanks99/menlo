using Menlo.Lib.Purchases;
using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.Enums;
using Menlo.Lib.Purchases.ValueObjects;
using Microsoft.EntityFrameworkCore;

namespace Menlo.Application.Purchases;

/// <summary>
/// Gives unsorted items the product that the search by spelling and the search by meaning both put first. One run goes
/// through <see cref="PrepareAsync"/>, <see cref="KeepAsync"/> for the vectors that are missing, and
/// <see cref="MatchAsync"/>. Only one worker may do it at a time.
/// </summary>
/// <param name="context">Where the items and products are.</param>
/// <param name="sorting">What there is to sort.</param>
/// <param name="spelling">The search by spelling.</param>
/// <param name="meaning">The search by meaning.</param>
public sealed class SearchMatching(IPurchaseContext context, ItemSorting sorting, SpellingSearch spelling, MeaningSearch meaning)
{
    private MatchingRun? _run;
    private bool _again;
    private IReadOnlyList<(ProductId Id, string Text)> _products = [];
    private IReadOnlyList<string> _items = [];

    /// <summary>
    /// Finds out what the search by meaning needs. Vectors of another model, and those that nothing needs any more, are
    /// deleted.
    /// </summary>
    /// <param name="run">What the matches are made with now.</param>
    /// <param name="cancellationToken">A token to cancel it.</param>
    /// <returns>The texts that have no vector yet, as the model must get them.</returns>
    public async Task<IReadOnlyList<string>> PrepareAsync(MatchingRun run, CancellationToken cancellationToken)
    {
        _run = run;
        _again = await context.MatchingRuns.AsNoTracking().SingleOrDefaultAsync(cancellationToken) is not { } last || !last.IsLike(run);
        await LoadAsync(run.Model, cancellationToken);

        var names = await context.Products.AsNoTracking().Select(product => new { product.Id, product.Name }).ToListAsync(cancellationToken);
        var spellings = await context.Spellings
            .AsNoTracking()
            .Where(spelling => spelling.ProductId != null)
            .Select(spelling => new { Id = spelling.ProductId!.Value, spelling.ComparedText })
            .ToListAsync(cancellationToken);
        _products =
        [
            .. names.Select(product => (product.Id, EmbeddedText.OfProduct(product.Name)))
                .Concat(spellings.Select(spelling => (spelling.Id, EmbeddedText.OfProduct(spelling.ComparedText))))
                .Distinct()
        ];
        _items = [.. (await sorting.OpenAsync(_again, cancellationToken)).Select(item => EmbeddedText.OfItem(item.Text)).Distinct()];

        HashSet<string> needed = [.. _products.Select(product => product.Text), .. _items];
        string[] unneeded = [.. meaning.Vectors.Keys.Where(text => !needed.Contains(text))];
        if (unneeded.Length > 0)
        {
            await context.TextVectors.Where(vector => unneeded.Contains(vector.Text)).ExecuteDeleteAsync(cancellationToken);
            foreach (string text in unneeded)
            {
                meaning.Vectors.Remove(text);
            }
        }

        return [.. needed.Where(text => !meaning.Vectors.ContainsKey(text))];
    }

    /// <summary>
    /// Keeps vectors that the model made.
    /// </summary>
    /// <param name="vectors">The vectors.</param>
    /// <param name="cancellationToken">A token to cancel it.</param>
    public async Task KeepAsync(IReadOnlyList<TextVector> vectors, CancellationToken cancellationToken)
    {
        context.TextVectors.AddRange(vectors);
        await context.SaveChangesAsync(cancellationToken);
        context.LetGo(vectors);
        foreach (TextVector vector in vectors)
        {
            meaning.Vectors[vector.Text] = vector;
        }
    }

    /// <summary>
    /// Matches the unsorted items. After a change to what the matches are made with, it also looks again at the items that
    /// the searches found before, which may be unsorted afterwards. What comes from a member is never touched.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel it.</param>
    /// <returns>How many items were matched, matched with another product or unsorted.</returns>
    public async Task<int> MatchAsync(CancellationToken cancellationToken)
    {
        MatchingRun run = _run ?? throw new InvalidOperationException($"Call {nameof(PrepareAsync)} first.");
        meaning.Use(
            [.. _products.Select(product => (product.Id, meaning.Vectors[product.Text]))],
            _items.ToDictionary(text => text, text => meaning.Vectors[text], StringComparer.Ordinal));

        Dictionary<string, ProductId?> found = await SearchAsync(run, cancellationToken);
        for (int attempt = 1; ; attempt++)
        {
            List<object> changed = await ChangeAsync(found, cancellationToken);
            int matches = changed.Count;
            if (_again)
            {
                changed.Add(await RememberAsync(run, cancellationToken));
            }

            if (changed.Count == 0 || await context.TrySaveAsync(changed, attempt, cancellationToken))
            {
                return matches;
            }
        }
    }

    // Vectors of the same model are read once, and kept in memory from then on
    private async Task LoadAsync(string model, CancellationToken cancellationToken)
    {
        if (meaning.Model == model)
        {
            return;
        }

        meaning.Pause();
        meaning.Model = null;
        meaning.Vectors.Clear();
        await context.TextVectors.Where(vector => vector.Model != model).ExecuteDeleteAsync(cancellationToken);
        await foreach (TextVector vector in context.TextVectors.AsNoTracking().AsAsyncEnumerable().WithCancellation(cancellationToken))
        {
            meaning.Vectors[vector.Text] = vector;
        }

        meaning.Model = model;
    }

    // What each text is, or null when a member must say it. Texts that are compared the same are searched once
    private async Task<Dictionary<string, ProductId?>> SearchAsync(MatchingRun run, CancellationToken cancellationToken)
    {
        Dictionary<string, ProductId?> found = new(StringComparer.Ordinal);
        foreach (UnmatchedItem item in await sorting.OpenAsync(_again, cancellationToken))
        {
            string text = EmbeddedText.OfItem(item.Text);
            if (!found.ContainsKey(text) && meaning.Find(item.Text) is { Count: > 0 } meant)
            {
                found[text] = SearchRule.Match(await spelling.FindAsync(item.Text, cancellationToken), meant, run.MinSpellingScore);
            }
        }

        return found;
    }

    // Members may have answered or removed something since the searches, so the items and products are read again
    private async Task<List<object>> ChangeAsync(Dictionary<string, ProductId?> found, CancellationToken cancellationToken)
    {
        ProductId[] products = [.. found.Values.OfType<ProductId>().Distinct()];
        HashSet<ProductId> existing = [.. await context.Products.Where(product => products.Contains(product.Id)).Select(product => product.Id).ToListAsync(cancellationToken)];
        List<UnmatchedItem> open = await sorting.OpenAsync(_again, cancellationToken);
        Dictionary<SpellingKey, Spelling> known = await sorting.KnownAsync(open, cancellationToken);
        Dictionary<PurchasedItemId, ItemMatch> before = _again
            ? await context.ItemMatches
                .Where(match => match.Origin == MatchOrigin.Searches)
                .ToDictionaryAsync(match => new PurchasedItemId(match.PurchaseId, match.Position), cancellationToken)
            : [];

        List<object> changed = [];
        foreach (UnmatchedItem item in open.Where(item => !known.ContainsKey(item.Key)))
        {
            if (!found.TryGetValue(EmbeddedText.OfItem(item.Text), out ProductId? product))
            {
                continue;
            }

            ProductId? now = product is { } id && existing.Contains(id) ? id : null;
            ItemMatch? match = before.GetValueOrDefault(item.Id);
            if (now == match?.ProductId)
            {
                continue;
            }

            if (now is not { } other)
            {
                context.ItemMatches.Remove(match!);
            }
            else if (match is null)
            {
                match = ItemMatch.Found(item.Id, other);
                context.ItemMatches.Add(match);
            }
            else
            {
                match.FindAgain(other);
            }

            changed.Add(match!);
        }

        context.LetGo(before.Values.Except(changed));
        return changed;
    }

    private async Task<MatchingRun> RememberAsync(MatchingRun run, CancellationToken cancellationToken)
    {
        if (await context.MatchingRuns.SingleOrDefaultAsync(cancellationToken) is { } last)
        {
            last.ReplaceWith(run);
            return last;
        }

        MatchingRun first = MatchingRun.With(run.Model, run.MinSpellingScore);
        context.MatchingRuns.Add(first);
        return first;
    }
}
