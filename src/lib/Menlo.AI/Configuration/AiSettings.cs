namespace Menlo.AI.Configuration;

/// <summary>
/// Configuration settings for AI services, bound from <c>Menlo:AI</c>.
/// </summary>
public sealed class AiSettings
{
    public const string SectionName = "Menlo:AI";

    /// <summary>
    /// Base URL of the OpenAI-compatible llama.cpp server, including <c>/v1</c>. Required.
    /// </summary>
    public Uri? Endpoint { get; init; }

    /// <summary>
    /// Model name the server serves for chat. Matches a section name in the llama.cpp preset.
    /// </summary>
    public string ChatModel { get; init; } = "qwen3.5-4b";

    /// <summary>
    /// Model name the server serves for decisions, such as whether a suggestion is added or dismissed. Optional: when blank,
    /// decisions use <see cref="ChatModel"/>. A separate key so decisions can move to a stronger model.
    /// </summary>
    public string? DecisionModel { get; init; }

    /// <summary>
    /// The model decisions are asked of: <see cref="DecisionModel"/>, or <see cref="ChatModel"/> when that is blank.
    /// </summary>
    public string ResolvedDecisionModel => string.IsNullOrWhiteSpace(DecisionModel) ? ChatModel : DecisionModel;

    /// <summary>
    /// Optional API key for the server. llama.cpp needs none unless started with <c>--api-key</c>.
    /// </summary>
    public string? ApiKey { get; init; }

    /// <summary>
    /// Let the model think before answering. Off by default: each request asks the chat template not to think.
    /// </summary>
    public bool EnableThinking { get; init; }

    /// <summary>
    /// Model name the server serves for vision. A separate key from <see cref="ChatModel"/> so vision can move to another
    /// model later; the model needs its image projector enabled.
    /// </summary>
    public string VisionModel { get; init; } = "qwen3.5-4b";

    /// <summary>
    /// Model name the server serves for comparing the meaning of texts. Optional: when blank, Menlo compares only the
    /// spelling of purchased items, and matches none of them by its searches.
    /// </summary>
    public string? EmbeddingModel { get; init; }

    /// <summary>
    /// How long one vision call may take before it is cancelled. A photo can take minutes on CPU, so the default matches
    /// llama-server's 600 s <c>--timeout</c> on the production VM.
    /// </summary>
    public TimeSpan VisionTimeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// How long the chat call that maps a receipt's items, or a statement's merchants, onto budget lines may take before it
    /// is cancelled. It is a short text call, but a CPU server may be slow with a long list of lines.
    /// </summary>
    public TimeSpan MappingTimeout { get; init; } = TimeSpan.FromMinutes(3);

    /// <summary>
    /// How long one call that writes a story of Insights may take before it is cancelled. It starts once the call is through
    /// the model gate.
    /// </summary>
    public TimeSpan StoryTimeout { get; init; } = TimeSpan.FromMinutes(3);

    /// <summary>
    /// How long the analysis agent's whole run, every model call and tool call in it, may take before it is cancelled. It
    /// starts once the run is through the model gate.
    /// </summary>
    public TimeSpan AnalysisTimeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// How many times the analysis agent may go back to the model after a tool call in one run. When it is reached, the
    /// run stops and the pass fails as invalid.
    /// </summary>
    public int AnalysisMaxIterations { get; init; } = 12;

    /// <summary>
    /// How long the proposal agent's whole run, every model call and tool call in it, may take before it is cancelled. It
    /// starts once the run is through the model gate.
    /// </summary>
    public TimeSpan ProposalTimeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// How many times the proposal agent may go back to the model after a tool call in one run. When it is reached, the
    /// run stops and the pass fails as invalid.
    /// </summary>
    public int ProposalMaxIterations { get; init; } = 20;
}
