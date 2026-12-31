using Menlo.AI.Analysis;
using Menlo.AI.Configuration;
using Menlo.AI.Interfaces;
using Menlo.AI.Proposals;
using Menlo.AI.Services;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using OpenAI;
using System.ClientModel;
using System.ClientModel.Primitives;

namespace Menlo.AI.Extensions;

/// <summary>
/// Extension methods for registering Menlo AI services
/// </summary>
public static class ServiceCollectionExtensions
{
    // llama.cpp ignores the key unless it was started with --api-key, but the OpenAI client requires one.
    private const string NoApiKey = "no-key";

    // A day is far beyond any real call and keeps the timeout (plus margin) within what CancelAfter accepts.
    private static readonly TimeSpan MaxVisionTimeout = TimeSpan.FromDays(1);
    private static readonly TimeSpan NetworkTimeoutMargin = TimeSpan.FromMinutes(1);

    extension(IHostApplicationBuilder builder)
    {
        /// <summary>
        /// Add Menlo AI services, talking to the OpenAI-compatible llama.cpp server configured in <c>Menlo:AI</c>.
        /// </summary>
        /// <remarks>
        /// The OpenAI client uses its own HTTP transport, not <c>IHttpClientFactory</c>, so the service defaults'
        /// resilience handler (and its short attempt timeout) does not apply to model calls. Register a
        /// <see cref="PipelineTransport"/> to replace the transport, for example with a stub in tests.
        /// </remarks>
        public IHostApplicationBuilder AddMenloAi()
        {
            builder.Services
                .AddOptions<AiSettings>()
                .Bind(builder.Configuration.GetSection(AiSettings.SectionName))
                .Validate(settings => settings.Endpoint is not null, $"{AiSettings.SectionName}:Endpoint is required.")
                .Validate(
                    settings => settings.Endpoint is null || (settings.Endpoint.IsAbsoluteUri && settings.Endpoint.Scheme is "http" or "https"),
                    $"{AiSettings.SectionName}:Endpoint must be an absolute http or https URL.")
                .Validate(settings => !string.IsNullOrWhiteSpace(settings.ChatModel), $"{AiSettings.SectionName}:ChatModel is required.")
                .Validate(settings => !string.IsNullOrWhiteSpace(settings.VisionModel), $"{AiSettings.SectionName}:VisionModel is required.")
                .Validate(
                    settings => settings.VisionTimeout > TimeSpan.Zero && settings.VisionTimeout <= MaxVisionTimeout,
                    $"{AiSettings.SectionName}:VisionTimeout must be positive and at most {MaxVisionTimeout}.")
                .Validate(
                    settings => settings.MappingTimeout > TimeSpan.Zero && settings.MappingTimeout <= MaxVisionTimeout,
                    $"{AiSettings.SectionName}:MappingTimeout must be positive and at most {MaxVisionTimeout}.")
                .Validate(
                    settings => settings.StoryTimeout > TimeSpan.Zero && settings.StoryTimeout <= MaxVisionTimeout,
                    $"{AiSettings.SectionName}:StoryTimeout must be positive and at most {MaxVisionTimeout}.")
                .Validate(
                    settings => settings.AnalysisTimeout > TimeSpan.Zero && settings.AnalysisTimeout <= MaxVisionTimeout,
                    $"{AiSettings.SectionName}:AnalysisTimeout must be positive and at most {MaxVisionTimeout}.")
                .Validate(
                    settings => settings.AnalysisMaxIterations is >= 1 and <= 100,
                    $"{AiSettings.SectionName}:AnalysisMaxIterations must be from 1 to 100.")
                .Validate(
                    settings => settings.ProposalTimeout > TimeSpan.Zero && settings.ProposalTimeout <= MaxVisionTimeout,
                    $"{AiSettings.SectionName}:ProposalTimeout must be positive and at most {MaxVisionTimeout}.")
                .Validate(
                    settings => settings.ProposalMaxIterations is >= 1 and <= 100,
                    $"{AiSettings.SectionName}:ProposalMaxIterations must be from 1 to 100.")
                .ValidateOnStart();

            builder.Services.AddSingleton<IChatClient>(sp =>
            {
                AiSettings settings = sp.GetRequiredService<IOptions<AiSettings>>().Value;
                return CreateClient(sp, settings, _ => { }).GetChatClient(settings.ChatModel).AsIChatClient();
            });
            builder.Services.AddSingleton<AIAgent>(sp => sp.GetRequiredService<IChatClient>().AsAIAgent());

            // Decisions get their own client so they can move to a stronger model. Callers build their own agents and
            // options over it (each decision runs in a fresh context), so the client itself asks the model not to think.
            builder.Services.AddKeyedSingleton<IChatClient>(AiClientKeys.Decision, (sp, _) =>
            {
                AiSettings settings = sp.GetRequiredService<IOptions<AiSettings>>().Value;
                return CreateClient(sp, settings, _ => { })
                    .GetChatClient(settings.ResolvedDecisionModel)
                    .AsIChatClient()
                    .AsBuilder()
                    .ConfigureOptions(options => LlamaChatOptions.Apply(options, settings.EnableThinking))
                    .Build(sp);
            });

            // A story can take longer than the SDK's network timeout too, and with the model down a retry only costs the night
            builder.Services.AddKeyedSingleton<IChatClient>(AiClientKeys.Story, (sp, _) =>
            {
                AiSettings settings = sp.GetRequiredService<IOptions<AiSettings>>().Value;
                return CreatePatientClient(sp, settings, settings.StoryTimeout).GetChatClient(settings.ChatModel).AsIChatClient();
            });

            // Vision calls can take minutes, so they get their own client: the SDK's 100 s network timeout would cut them
            // off, and its retries would repeat a call that already ran to the timeout. VisionService enforces the timeout;
            // the network timeout sits a margin above it, so it never fires first.
            builder.Services.AddKeyedSingleton<AIAgent>(VisionService.AgentKey, (sp, _) =>
            {
                AiSettings settings = sp.GetRequiredService<IOptions<AiSettings>>().Value;
                return CreatePatientClient(sp, settings, settings.VisionTimeout).GetChatClient(settings.VisionModel).AsIChatClient().AsAIAgent();
            });

            // Only asked for when there is an embedding model
            builder.Services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(sp =>
            {
                AiSettings settings = sp.GetRequiredService<IOptions<AiSettings>>().Value;
                return CreatePatientClient(sp, settings, Embedder.Timeout).GetEmbeddingClient(settings.EmbeddingModel).AsIEmbeddingGenerator();
            });

            // Every model call goes through one gate: llama-server answers one request at a time
            builder.Services.AddSingleton<IModelGate, ModelGate>();
            builder.Services.AddHttpClient(nameof(ModelProbe));
            builder.Services.AddSingleton<IModelProbe, ModelProbe>();
            builder.Services.AddScoped<IChatService, ChatService>();
            builder.Services.AddScoped<IVisionService, VisionService>();
            builder.Services.AddScoped<IReceiptReader, ReceiptReader>();
            builder.Services.AddScoped<IReceiptItemMapper, ReceiptItemMapper>();
            builder.Services.AddScoped<IMerchantMapper, MerchantMapper>();
            builder.Services.AddScoped<IEmbedder, Embedder>();
            builder.Services.AddScoped<IStoryWriter, StoryWriter>();
            builder.Services.AddScoped<AnalysisAgent>();
            builder.Services.AddScoped<ProposalAgent>();

            return builder;
        }
    }

    // For calls with a timeout of their own, which the network timeout must not come before
    private static OpenAIClient CreatePatientClient(IServiceProvider sp, AiSettings settings, TimeSpan timeout) =>
        CreateClient(sp, settings, options =>
        {
            options.NetworkTimeout = timeout + NetworkTimeoutMargin;
            options.RetryPolicy = new ClientRetryPolicy(maxRetries: 0);
        });

    private static OpenAIClient CreateClient(IServiceProvider sp, AiSettings settings, Action<OpenAIClientOptions> configure)
    {
        OpenAIClientOptions clientOptions = new() { Endpoint = settings.Endpoint };
        if (sp.GetService<PipelineTransport>() is { } transport)
        {
            clientOptions.Transport = transport;
        }

        configure(clientOptions);
        return new OpenAIClient(new ApiKeyCredential(string.IsNullOrWhiteSpace(settings.ApiKey) ? NoApiKey : settings.ApiKey), clientOptions);
    }
}
