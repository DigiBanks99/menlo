using Menlo.Lib.Budget;
using Menlo.Ui.Components;

namespace Menlo.Api.Ui.Shared;

/// <summary>
/// How a net or a line compares with its plan, in words and in colour.
/// </summary>
/// <param name="Text">The judgement in words.</param>
/// <param name="Tone">Its colour.</param>
public sealed record PlanJudgement(string Text, MnlTone Tone)
{
    /// <summary>The judgement of a band.</summary>
    public static PlanJudgement Of(VarianceBand band) => band.Name switch
    {
        nameof(VarianceBand.Better) => new("Better than plan", MnlTone.Info),
        nameof(VarianceBand.Worse) => new("Worse than plan", MnlTone.Warning),
        nameof(VarianceBand.WellWorse) => new("Well worse than plan", MnlTone.Error),
        _ => new("On plan", MnlTone.Success)
    };

    /// <summary>
    /// The colour of an effect on the net. An effect against the difference stays neutral, so good news in a bad month
    /// isn't red.
    /// </summary>
    /// <param name="effect">What it adds to the net.</param>
    /// <param name="difference">The net less the planned one.</param>
    public MnlTone ToneOf(decimal effect, decimal difference) =>
        Math.Sign(effect) == Math.Sign(difference) ? Tone : MnlTone.Neutral;
}
