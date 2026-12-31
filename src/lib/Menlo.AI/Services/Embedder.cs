using Menlo.AI.Configuration;
using Menlo.AI.Interfaces;
using Menlo.Lib.Purchases.Entities;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Menlo.AI.Services;

/// <summary>
/// Asks llama-server for vectors. Nothing is logged: what a household buys is private.
/// </summary>
internal sealed class Embedder(IServiceProvider services, IOptions<AiSettings> settings, IModelGate gate) : IEmbedder
{
    /// <summary>
    /// How long one call may take. The texts are short, but the server may have to load the model first.
    /// </summary>
    internal static readonly TimeSpan Timeout = TimeSpan.FromMinutes(3);

    public string? Model { get; } = string.IsNullOrWhiteSpace(settings.Value.EmbeddingModel) ? null : settings.Value.EmbeddingModel;

    public async Task<IReadOnlyList<TextVector>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(texts);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(texts.Count, IEmbedder.MaxTexts);
        string model = Model ?? throw new InvalidOperationException($"{AiSettings.SectionName}:EmbeddingModel is empty.");
        if (texts.Count == 0)
        {
            return [];
        }

        IEmbeddingGenerator<string, Embedding<float>> generator = services.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>();

        // The timeout starts once the call is through the gate: waiting behind another call must not count against it
        using IDisposable lease = await gate.EnterAsync(cancellationToken);
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);

        try
        {
            GeneratedEmbeddings<Embedding<float>> answer = await generator.GenerateAsync(texts, cancellationToken: timeout.Token);

            return answer.Count == texts.Count
                ? [.. texts.Zip(answer, (text, embedding) => TextVector.Of(text, model, embedding.Vector.Span))]
                : throw new InvalidOperationException($"The embedding model answered {answer.Count} of {texts.Count} texts.");
        }
        catch (OperationCanceledException ex) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"The embedding model did not answer within {Timeout}.", ex);
        }
    }
}
