using CSharpFunctionalExtensions;
using Menlo.Api.Auth;
using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget.Errors;
using Menlo.Ui.Components;
using Microsoft.AspNetCore.Http.Features;
using System.Globalization;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The proposal a member is working on, per year. While they work on one, the budget page's saves are staged into it
/// instead of changing the plan. It is kept in the member's session on the server, so it is theirs alone and lasts as
/// long as their browser session: one member working on a proposal doesn't redirect another's saves.
/// </summary>
internal static class BudgetWork
{
    /// <summary>
    /// The proposal the signed-in member is working on in a year, or null when they work on the plan. A proposal that
    /// has since been dismissed or committed, by anyone, is forgotten.
    /// </summary>
    public static async Task<ProposalDto?> CurrentAsync(
        HttpContext context,
        int year,
        BudgetProposalHandlers proposals,
        CancellationToken cancellationToken) =>
        (await StateAsync(context, year, proposals, cancellationToken)).Proposal;

    /// <summary>
    /// What the signed-in member is working on in a year: a proposal, the plan, or a proposal that has gone since they
    /// started, which is then forgotten. A save made while it is lost is refused once (see <see cref="Lost"/>), so it
    /// doesn't change the plan when the member meant to stage it.
    /// </summary>
    public static async Task<BudgetWorkState> StateAsync(
        HttpContext context,
        int year,
        BudgetProposalHandlers proposals,
        CancellationToken cancellationToken)
    {
        if (SessionOf(context) is not { } session || KeyOf(context, year) is not { } key)
        {
            return BudgetWorkState.Plan;
        }

        await session.LoadAsync(cancellationToken);
        if (!Guid.TryParse(session.GetString(key), out Guid proposalId))
        {
            return BudgetWorkState.Plan;
        }

        ProposalDto? proposal = (await proposals.ListAsync(year, cancellationToken))?.FirstOrDefault(p => p.Id == proposalId);
        if (proposal is null)
        {
            session.Remove(key);
            return new BudgetWorkState(null, Lost: true);
        }

        return new BudgetWorkState(proposal, Lost: false);
    }

    /// <summary>Starts working on a proposal. Returns false when there is no signed-in member to keep it for.</summary>
    public static bool Start(HttpContext context, int year, Guid proposalId)
    {
        if (SessionOf(context) is not { } session || KeyOf(context, year) is not { } key)
        {
            return false;
        }

        session.SetString(key, proposalId.ToString());
        return true;
    }

    /// <summary>Stops working on a year's proposal, if one was being worked on: saves go to the plan again.</summary>
    public static void Stop(HttpContext context, int year)
    {
        if (SessionOf(context) is { } session && KeyOf(context, year) is { } key)
        {
            session.Remove(key);
        }
    }

    /// <summary>
    /// The plan as the page shows it: previewed with the proposal being worked on, so what it changes shows, or the
    /// stored plan when none is.
    /// </summary>
    /// <returns>The plan, or null when the year has no budget, and what the member is working on.</returns>
    public static async Task<(PlanDto? Plan, BudgetWorkState Work)> PlanAsync(
        HttpContext context,
        int year,
        BudgetPlanHandlers plans,
        BudgetProposalHandlers proposals,
        CancellationToken cancellationToken)
    {
        BudgetWorkState work = await StateAsync(context, year, proposals, cancellationToken);
        if (work.Proposal is not { } working)
        {
            return (await plans.GetAsync(year, cancellationToken), work);
        }

        Result<PlanDto, BudgetError> preview = await plans.GetAsync(year, [working.Id], cancellationToken);
        return preview.IsSuccess
            ? (preview.Value, work)
            : (await plans.GetAsync(year, cancellationToken), BudgetWorkState.Plan);
    }

    /// <summary>
    /// The plan as the page shows it: previewed with the proposals the member has switched on, in the order they were
    /// switched on, and then the one they work on, so what they change shows. A proposal that conflicts with one
    /// before it is blocked and left out, and says why. The category forms are filled from the stored plan while the
    /// member works on the plan, so saving one never commits what a preview shows.
    /// </summary>
    public static async Task<BudgetPageState> PageAsync(
        HttpContext context,
        int year,
        BudgetPlanHandlers plans,
        BudgetProposalHandlers proposals,
        CancellationToken cancellationToken)
    {
        BudgetWorkState work = await StateAsync(context, year, proposals, cancellationToken);
        IReadOnlyList<Guid> on = await BudgetSwitchedOn.IdsAsync(context, year, proposals, cancellationToken);
        List<Guid> ids = [.. on];
        if (work.Proposal is { } working && !ids.Contains(working.Id))
        {
            ids.Add(working.Id);
        }

        PlanDto? stored = await plans.GetAsync(year, cancellationToken);
        if (ids.Count == 0 || stored is null)
        {
            return new BudgetPageState(stored, stored, work, [], []);
        }

        Result<PlanDto, BudgetError> preview = await plans.GetAsync(year, ids, cancellationToken);
        if (preview.IsFailure)
        {
            return new BudgetPageState(stored, stored, BudgetWorkState.Plan, [], []);
        }

        return new BudgetPageState(preview.Value, work.Proposal is null ? stored : preview.Value, work, on, ids);
    }

    /// <summary>
    /// The answer to a save made while the proposal being worked on has gone: nothing is saved, the panel closes, and
    /// the frame reloads without the banner, so the next save goes to the plan knowingly.
    /// </summary>
    public static IResult Lost(HttpContext context) =>
        new HxResponse()
            .Toast(LostMessage, MnlTone.Error)
            .ClosePanel()
            .Raise(UiEvents.BudgetChanged)
            .NoContent(context);

    /// <summary>What <see cref="Lost"/> says.</summary>
    public const string LostMessage =
        "The proposal you were working on was dismissed or committed, so nothing was saved. Saves go to the plan again.";

    /// <summary>Why a save can't go into the proposal being worked on, such as a changed line, which a proposal can't hold.</summary>
    /// <param name="what">What was being saved, such as "Changing a line".</param>
    /// <param name="proposal">The proposal being worked on.</param>
    public static string CantHold(string what, ProposalDto proposal) =>
        $"{what} can't go into a proposal. Stop working on {proposal.Name} to save it to the plan.";

    /// <summary>Why a trigger can't be marked as happened, or as not happened, while a proposal is being worked on.</summary>
    /// <param name="proposal">The proposal being worked on.</param>
    public static string CantMark(ProposalDto proposal) =>
        $"Marking a trigger records what happened, so it can't go into a proposal. Stop working on {proposal.Name} first.";

    /// <summary>Why a trigger can't be removed while a proposal is being worked on.</summary>
    /// <param name="proposal">The proposal being worked on.</param>
    public static string CantRemoveTrigger(ProposalDto proposal) =>
        $"Removing a trigger can't go into a proposal. Stop working on {proposal.Name} to remove it from the plan.";

    /// <summary>Why a year's budget can't be deleted while a proposal in it is being worked on.</summary>
    /// <param name="proposal">The proposal being worked on.</param>
    public static string CantDelete(ProposalDto proposal) =>
        $"Deleting a budget can't go into a proposal. Stop working on {proposal.Name} first.";

    // Without session middleware, as in a test host that leaves it out, nothing is kept
    private static ISession? SessionOf(HttpContext context) => context.Features.Get<ISessionFeature>()?.Session;

    private static string? KeyOf(HttpContext context, int year) =>
        UserSessionClaims.FindUserId(context.User) is { } user
            ? $"budget:work:{user.Value:N}:{year.ToString(CultureInfo.InvariantCulture)}"
            : null;
}

/// <summary>
/// What a member is working on in a year.
/// </summary>
/// <param name="Proposal">The proposal their saves are staged into, or null while they go to the plan.</param>
/// <param name="Lost">Whether they were working on a proposal that has since been dismissed or committed.</param>
internal sealed record BudgetWorkState(ProposalDto? Proposal, bool Lost)
{
    /// <summary>Working on the plan.</summary>
    public static BudgetWorkState Plan { get; } = new(null, false);
}

/// <summary>
/// The plan the page shows, and what it was previewed with.
/// </summary>
/// <param name="Plan">The plan for the grid, previewed with the proposals switched on and the one being worked on.</param>
/// <param name="FormPlan">The plan the category forms are filled from: the stored plan while the member works on the
/// plan, so saving a form doesn't commit a preview.</param>
/// <param name="Work">What the member is working on.</param>
/// <param name="On">The proposals switched on, first switched on first.</param>
/// <param name="Previewed">The proposals the plan was previewed with: the ones switched on in order, then the one being
/// worked on if it isn't among them. The month table previews the same list. Empty when nothing is previewed.</param>
internal sealed record BudgetPageState(
    PlanDto? Plan,
    PlanDto? FormPlan,
    BudgetWorkState Work,
    IReadOnlyList<Guid> On,
    IReadOnlyList<Guid> Previewed);
