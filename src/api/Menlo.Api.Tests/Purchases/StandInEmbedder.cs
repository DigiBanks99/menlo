using Menlo.AI.Interfaces;
using Menlo.Lib.Purchases.Entities;
using System.Collections.Concurrent;

namespace Menlo.Api.Tests.Purchases;

/// <summary>
/// Stands in for the embedding model: two texts mean the same when they are the same, or when a test says so.
/// </summary>
internal sealed class StandInEmbedder(params string[][] same) : IEmbedder
{
    private const int Size = 64;

    private readonly ConcurrentDictionary<string, int> _directions = new(
        same.Index().SelectMany(texts => texts.Item.Select(text => KeyValuePair.Create(text, texts.Index))));

    public string? Model { get; init; } = "stand-in";

    /// <summary>Whether it can't be reached.</summary>
    public bool IsAway { get; set; }

    /// <summary>What it does before it answers, for something that happens while it is busy.</summary>
    public Func<Task>? Meanwhile { get; set; }

    /// <summary>Every text it was asked for.</summary>
    public ConcurrentQueue<string> Asked { get; } = [];

    public async Task<IReadOnlyList<TextVector>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken = default)
    {
        foreach (string text in texts)
        {
            Asked.Enqueue(text);
        }

        if (IsAway)
        {
            throw new HttpRequestException("The model is away.");
        }

        if (Meanwhile is { } meanwhile)
        {
            await meanwhile();
        }

        return [.. texts.Select(text => TextVector.Of(text, Model!, DirectionOf(text)))];
    }

    private float[] DirectionOf(string text)
    {
        float[] numbers = new float[Size];
        numbers[_directions.GetOrAdd(text[(text.LastIndexOf(": ", StringComparison.Ordinal) + 2)..], _ => _directions.Count + same.Length)] = 1;
        return numbers;
    }
}
