using Menlo.AI.Configuration;
using Menlo.AI.Interfaces;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Menlo.AI.Services;

/// <summary>
/// Sends an image and a prompt to the vision model as one user message. Prompts and images are not logged.
/// </summary>
internal sealed class VisionService(
    ILogger<VisionService> logger,
    [FromKeyedServices(VisionService.AgentKey)] AIAgent agent,
    IOptions<AiSettings> settings,
    IModelGate gate) : IVisionService
{
    /// <summary>The service key of the vision model's agent.</summary>
    public const string AgentKey = "Menlo.AI.Vision";

    internal const string TranscribePrompt =
        "Transcribe the hand-written text in this image exactly as written. Reply with the text only, keeping its " +
        "line breaks. Write [illegible] for any word you cannot read.";

    private static readonly string[] SupportedMediaTypes = ["image/jpeg", "image/png", "image/webp"];

    private readonly ChatClientAgentRunOptions _runOptions = new(LlamaChatOptions.Create(settings.Value.EnableThinking));
    private readonly bool _enableThinking = settings.Value.EnableThinking;
    private readonly TimeSpan _timeout = settings.Value.VisionTimeout;

    public Task<string> AnalyzeImageAsync(byte[] imageData, string mediaType, string prompt,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        ArgumentNullException.ThrowIfNull(imageData);
        return AskAsync([imageData], mediaType, prompt, null, null, cancellationToken);
    }

    public Task<string> AnalyzeImagesAsync(IReadOnlyList<byte[]> images, string mediaType, string prompt,
        ChatResponseFormat? responseFormat = null, Func<CancellationToken, Task>? started = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        ArgumentNullException.ThrowIfNull(images);
        if (images.Count == 0)
        {
            throw new ArgumentException("There are no images.", nameof(images));
        }

        return AskAsync(images, mediaType, prompt, responseFormat, started, cancellationToken);
    }

    public Task<string> ExtractTextAsync(byte[] imageData, string mediaType, CancellationToken cancellationToken = default) =>
        AskAsync([imageData], mediaType, TranscribePrompt, null, null, cancellationToken);

    private async Task<string> AskAsync(
        IReadOnlyList<byte[]> images,
        string mediaType,
        string prompt,
        ChatResponseFormat? responseFormat,
        Func<CancellationToken, Task>? started,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mediaType);
        if (images.Any(image => image is null || image.Length == 0))
        {
            throw new ArgumentException("The image is empty.", "imageData");
        }

        if (!SupportedMediaTypes.Contains(mediaType, StringComparer.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                $"The media type '{mediaType}' is not supported. Use one of: {string.Join(", ", SupportedMediaTypes)}.",
                nameof(mediaType));
        }

        List<AIContent> parts = [new TextContent(prompt)];
        parts.AddRange(images.Select(image => new DataContent(image, mediaType.ToLowerInvariant())));
        ChatMessage message = new(ChatRole.User, parts);

        ChatClientAgentRunOptions runOptions = _runOptions;
        if (responseFormat is not null)
        {
            ChatOptions chatOptions = LlamaChatOptions.Create(_enableThinking);
            chatOptions.ResponseFormat = responseFormat;
            runOptions = new ChatClientAgentRunOptions(chatOptions);
        }

        // The timeout starts once the call is through the gate: waiting behind another call must not count against it
        using IDisposable lease = await gate.EnterAsync(cancellationToken);
        if (started is not null)
        {
            await started(cancellationToken);
        }

        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);

        try
        {
            logger.VisionServiceCallStarted(images.Count, mediaType, prompt);
            AgentResponse response = await agent.RunAsync(message, options: runOptions, cancellationToken: timeout.Token);
            logger.VisionServiceCallCompleted(images.Count, mediaType, prompt, response.Text ?? string.Empty);
            return response.Text ?? string.Empty;
        }
        catch (OperationCanceledException ex) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            // Tell a timeout apart from the caller cancelling, which would otherwise look the same.
            throw new TimeoutException($"The vision model did not answer within {_timeout}.", ex);
        }
    }
}
