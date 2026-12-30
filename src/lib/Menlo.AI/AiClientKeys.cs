namespace Menlo.AI;

/// <summary>
/// Service keys for the keyed model clients <c>AddMenloAi</c> registers.
/// </summary>
public static class AiClientKeys
{
    /// <summary>
    /// The <see cref="Microsoft.Extensions.AI.IChatClient"/> for the decision model, <c>Menlo:AI:DecisionModel</c>
    /// (falling back to <c>Menlo:AI:ChatModel</c>). Resolve it with <c>[FromKeyedServices(AiClientKeys.Decision)]</c>.
    /// </summary>
    public const string Decision = "Menlo.AI.Decision";

    /// <summary>
    /// The <see cref="Microsoft.Extensions.AI.IChatClient"/> that writes the stories of Insights with
    /// <c>Menlo:AI:ChatModel</c>. It waits as long as <c>Menlo:AI:StoryTimeout</c> and never retries by itself.
    /// </summary>
    internal const string Story = "Menlo.AI.Story";
}
