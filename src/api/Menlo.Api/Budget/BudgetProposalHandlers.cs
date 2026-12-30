using CSharpFunctionalExtensions;
using Menlo.Application.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.EntityFrameworkCore;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Budget;

/// <summary>
/// What can be done with a budget's proposals: create one, rename it, dismiss it, commit it, list them, and stage changes
/// into one, edit them and take them out. The JSON endpoints, the budget page and the connector's tools call these.
/// </summary>
public sealed class BudgetProposalHandlers(
    IBudgetContext context,
    BudgetLineHandlers lines,
    BudgetPlanHandlers plans,
    TimeProvider time)
{
    /// <summary>
    /// Creates a proposal.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="request">The proposal's name.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save the budget. A caller that changes several things as one save passes
    /// <see langword="false"/> and saves itself.</param>
    /// <returns>The new proposal, or why it is refused: the year has no budget, or the name is blank or too long.</returns>
    public async Task<Result<ProposalDto, BudgetError>> CreateAsync(
        int year,
        CreateProposalRequest request,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await FindAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        Result<Proposal, BudgetError> created = budget.CreateProposal(request.Name);
        if (created.IsFailure)
        {
            return created.Error;
        }

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return ToDto(created.Value, budget);
    }

    /// <summary>
    /// Offers a suggestion for a line, as the agent: see <see cref="BudgetAggregate.Suggest"/>. A run calls this for
    /// each finding.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="request">The line, what the agent noticed, how the line is doing, and the name and reason.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>What came of it, or why it is refused: the year has no budget or no such line, the line is one the agent
    /// never changes, or the name or reason is blank or too long.</returns>
    public async Task<Result<SuggestionResultDto, BudgetError>> SuggestAsync(
        int year,
        SuggestRequest request,
        CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await FindAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        Result<SuggestionResult, BudgetError> suggested = budget.Suggest(
            new LineId(request.LineId),
            request.Trigger,
            request.Band,
            request.Name,
            request.Reason);
        if (suggested.IsFailure)
        {
            return suggested.Error;
        }

        await context.SaveChangesAsync(cancellationToken);

        return new SuggestionResultDto(
            suggested.Value.Outcome,
            suggested.Value.Proposal is { } proposal ? ToDto(proposal, budget) : null);
    }

    /// <summary>
    /// Runs the rules pass over a year and follows what it finds: each finding on a line the agent may change becomes a
    /// follow suggestion, see <see cref="BudgetAggregate.Follow"/>. A line the agent never changes (income, payslip and
    /// rental share lines) is left out, because a finding about it is only a fact. Everything is saved together. A run
    /// calls this.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>What came of each finding that could be followed, or why it is refused: the year has no budget.</returns>
    public async Task<Result<IReadOnlyList<SuggestionResultDto>, BudgetError>> FollowAsync(
        int year,
        CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await FindAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        Actuals actuals = await context.ReadActualsAsync(budget.Id, cancellationToken);
        List<SuggestionResultDto> results = [];
        List<(LineId, SuggestionTrigger)> produced = [];
        foreach (Finding finding in RulesPass.Run(year, currentMonth, budget.Lines, actuals))
        {
            Line line = budget.Lines.Single(l => l.Id == finding.LineId);
            if (line.Direction != LineDirection.Expense || line.PayslipId is not null || line.HasRentalShares)
            {
                continue;
            }

            Result<SuggestionResult, BudgetError> followed = budget.Follow(finding, actuals, currentMonth);
            if (followed.IsFailure)
            {
                return followed.Error;
            }

            if (followed.Value.Outcome != SuggestionOutcome.NothingToFollow)
            {
                produced.Add((finding.LineId, finding.Trigger));
                results.Add(new SuggestionResultDto(
                    followed.Value.Outcome,
                    followed.Value.Proposal is { } proposal ? ToDto(proposal, budget) : null));
            }
        }

        // The pass finished, so what it no longer finds is dismissed, as a member would
        budget.DismissSuggestionsNoLongerProduced(BudgetAggregate.RulesTriggers, produced);
        await context.SaveChangesAsync(cancellationToken);

        return results;
    }

    /// <summary>
    /// Writes the candidates the check accepted as suggestions: up to <see cref="ProposalCheck.MaxCandidates"/>, each a
    /// proposal marked as from the agent, with its reason and everything it changes. It replaces the agent's own open
    /// suggestion when the figures moved, leaves one a member worked on or dismissed, and needs no model.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="candidates">The checked candidates, in the order the check accepted them.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>What came of each candidate, or why it is refused: the year has no budget.</returns>
    public async Task<Result<IReadOnlyList<SuggestionResultDto>, BudgetError>> PublishAsync(
        int year,
        IReadOnlyList<CheckedCandidate> candidates,
        CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await FindAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        List<SuggestionResultDto> results = [];

        // What the check still accepts is still produced, including a candidate beyond the cap that isn't published
        // this time; only a candidate that came to nothing is not
        HashSet<(LineId, SuggestionTrigger)> produced =
        [
            .. candidates.Select(c => (c.Line.LineId, BudgetAggregate.TriggerOf(c.Kind)))
        ];
        foreach (CheckedCandidate candidate in candidates.OrderBy(c => c.Number).Take(ProposalCheck.MaxCandidates))
        {
            Result<SuggestionResult, BudgetError> suggested = budget.SuggestCandidate(candidate, currentMonth);
            if (suggested.IsFailure)
            {
                // A candidate the budget no longer allows, such as for a line removed since, doesn't stop the others
                continue;
            }

            if (suggested.Value.Outcome == SuggestionOutcome.NothingToFollow)
            {
                produced.Remove((candidate.Line.LineId, BudgetAggregate.TriggerOf(candidate.Kind)));
            }
            else
            {
                results.Add(new SuggestionResultDto(
                    suggested.Value.Outcome,
                    suggested.Value.Proposal is { } proposal ? ToDto(proposal, budget) : null));
            }
        }

        // The passes finished, so what they no longer produce is dismissed, as a member would
        budget.DismissSuggestionsNoLongerProduced(BudgetAggregate.NetTriggers, produced);
        await context.SaveChangesAsync(cancellationToken);

        return results;
    }

    /// <summary>
    /// Renames a proposal.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="proposalId">The proposal's ID.</param>
    /// <param name="request">The new name.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save the budget. A caller that changes several things as one save passes
    /// <see langword="false"/> and saves itself.</param>
    /// <returns>The renamed proposal, or why it is refused: the year has no budget or no such proposal, or the name is
    /// blank or too long.</returns>
    public async Task<Result<ProposalDto, BudgetError>> RenameAsync(
        int year,
        Guid proposalId,
        RenameProposalRequest request,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await FindAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        Result<Proposal, BudgetError> renamed = budget.RenameProposal(new ProposalId(proposalId), request.Name);
        if (renamed.IsFailure)
        {
            return renamed.Error;
        }

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return ToDto(renamed.Value, budget);
    }

    /// <summary>
    /// Dismisses a proposal: it is deleted, and the plan stays as it was.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="proposalId">The proposal's ID.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>Nothing on success, or why it is refused: the year has no budget or no such proposal.</returns>
    public async Task<UnitResult<BudgetError>> DismissAsync(int year, Guid proposalId, CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await FindAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        UnitResult<BudgetError> dismissed = budget.DismissProposal(new ProposalId(proposalId));
        if (dismissed.IsFailure)
        {
            return dismissed.Error;
        }

        await context.SaveChangesAsync(cancellationToken);

        return UnitResult.Success<BudgetError>();
    }

    /// <summary>
    /// Commits a proposal: every change in it is applied to the plan from the current month, as one commit, and the
    /// proposal is deleted. The plan's new changes and lines, their recalculated planned amounts and the deletion are
    /// saved together, in one transaction.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="proposalId">The proposal's ID.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The recalculated plan, or why it is refused: the year has no budget or no such proposal, every month of
    /// the year is frozen, or a change no longer fits its line.</returns>
    public async Task<Result<PlanDto, BudgetError>> CommitAsync(
        int year,
        Guid proposalId,
        CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await FindAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        Result<IReadOnlyList<CommittedLine>, BudgetError> committed = budget.CommitProposal(new ProposalId(proposalId), currentMonth);
        if (committed.IsFailure)
        {
            return committed.Error;
        }

        await context.CarryHomeLoanAsync(budget, currentMonth, cancellationToken);

        await context.SaveChangesAsync(cancellationToken);

        return (await plans.GetAsync(year, cancellationToken))!;
    }

    /// <summary>
    /// Stages a change into a proposal. The plan and its planned amounts are not touched.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="proposalId">The proposal's ID.</param>
    /// <param name="request">The change.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save the budget. A caller that changes several things as one save passes
    /// <see langword="false"/> and saves itself.</param>
    /// <returns>The staged change, or why it is refused: the year has no budget, proposal, line or trigger, the kind is
    /// missing or what it needs is, or the change breaks the rule of its kind.</returns>
    public async Task<Result<ProposalChangeDto, BudgetError>> StageAsync(
        int year,
        Guid proposalId,
        StageProposalChangeRequest request,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await FindAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        ProposalId id = new(proposalId);
        Result<ProposalChange, BudgetError> staged = await StageOneAsync(budget, id, request, cancellationToken);
        if (staged.IsFailure)
        {
            return staged.Error;
        }

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return ToDto(staged.Value, BudgetLineHandlers.BaseNames(budget));
    }

    /// <summary>
    /// Stages several changes into a proposal as one save: all of them are staged, or, when one is refused, none.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="proposalId">The proposal's ID.</param>
    /// <param name="requests">The changes, in order.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The staged changes, or why the first refused one is refused.</returns>
    public Task<Result<IReadOnlyList<ProposalChangeDto>, BudgetError>> StageAllAsync(
        int year,
        Guid proposalId,
        IReadOnlyList<StageProposalChangeRequest> requests,
        CancellationToken cancellationToken) =>
        StageAllAsync(
            year,
            proposalId,
            [.. requests.Select(request => (Func<IReadOnlyList<ProposalChangeDto>, StageProposalChangeRequest>)(_ => request))],
            cancellationToken);

    /// <summary>
    /// Stages several changes into a proposal as one save, where a change can name something staged before it, such as a
    /// new trigger: all of them are staged, or, when one is refused, none.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="proposalId">The proposal's ID.</param>
    /// <param name="requests">The changes, in order, each made from the changes staged before it.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The staged changes, or why the first refused one is refused.</returns>
    public async Task<Result<IReadOnlyList<ProposalChangeDto>, BudgetError>> StageAllAsync(
        int year,
        Guid proposalId,
        IReadOnlyList<Func<IReadOnlyList<ProposalChangeDto>, StageProposalChangeRequest>> requests,
        CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await FindAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        ProposalId id = new(proposalId);
        List<ProposalChangeDto> staged = [];
        foreach (Func<IReadOnlyList<ProposalChangeDto>, StageProposalChangeRequest> request in requests)
        {
            Result<ProposalChange, BudgetError> change = await StageOneAsync(budget, id, request(staged), cancellationToken);

            // Nothing is saved, so the changes staged before this one are dismissed with the request
            if (change.IsFailure)
            {
                return change.Error;
            }

            staged.Add(ToDto(change.Value, BudgetLineHandlers.BaseNames(budget)));
        }

        await context.SaveChangesAsync(cancellationToken);

        return staged;
    }

    /// <summary>
    /// Gives a change staged into a proposal other values. It keeps its ID, kind, line and place, and the plan and its
    /// planned amounts are not touched.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="proposalId">The proposal's ID.</param>
    /// <param name="changeId">The change's ID.</param>
    /// <param name="request">The new values. What is left out stays.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save the budget. A caller that changes several things as one save passes
    /// <see langword="false"/> and saves itself.</param>
    /// <returns>The edited change, or why it is refused: the year has no budget, or no such proposal or change, the change
    /// has none of the values given, or the reasons <see cref="BudgetAggregate.EditProposalChange"/> gives.</returns>
    public async Task<Result<ProposalChangeDto, BudgetError>> EditChangeAsync(
        int year,
        Guid proposalId,
        Guid changeId,
        EditProposalChangeRequest request,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await FindAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        ProposalId id = new(proposalId);
        ProposalChangeId proposalChangeId = new(changeId);
        ProposalChange? change = budget.Proposals.FirstOrDefault(p => p.Id == id)?.Changes.FirstOrDefault(c => c.Id == proposalChangeId);
        Result<ProposalChangeEdit, BudgetError> read = ToEdit(request, change?.Kind);
        if (read.IsFailure)
        {
            return read.Error;
        }

        ProposalChangeEdit edit = read.Value;
        IReadOnlyList<Payer> payers = edit.Payers ?? change?.Payers ?? [];
        Beneficiary? beneficiary = edit.Beneficiary ?? change?.Beneficiary;
        Result<ProposalChange, BudgetError> edited = budget.EditProposalChange(
            id,
            proposalChangeId,
            edit,
            BudgetCalendar.CurrentMonth(time.GetUtcNow()),
            await lines.SignedInAsync(payers, beneficiary, cancellationToken),
            await lines.ExistingAsync(beneficiary, cancellationToken),
            (edit.RentalUnitId ?? change?.RentalUnitId) is { } unitId ? await ExistingUnitsAsync(unitId, cancellationToken) : new HashSet<RentalUnitId>());
        if (edited.IsFailure)
        {
            return edited.Error;
        }

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return ToDto(edited.Value, BudgetLineHandlers.BaseNames(budget));
    }

    /// <summary>
    /// Takes a change out of a proposal. Only the change leaves: the rest of the proposal and the plan stay as they
    /// are, except that taking out a new line or trigger also takes out the changes that name it.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="proposalId">The proposal's ID.</param>
    /// <param name="changeId">The change's ID.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save the budget. A caller that changes several things as one save passes
    /// <see langword="false"/> and saves itself.</param>
    /// <returns>The other changes that left with it, none for most, or why it is refused: the year has no budget, or no
    /// such proposal or change.</returns>
    public async Task<Result<IReadOnlyList<ProposalChangeDto>, BudgetError>> TakeOutAsync(
        int year,
        Guid proposalId,
        Guid changeId,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await FindAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        Proposal? proposal = budget.Proposals.FirstOrDefault(p => p.Id == new ProposalId(proposalId));
        ProposalChange[] before = [.. proposal?.Changes ?? []];
        UnitResult<BudgetError> takenOut = budget.TakeOutProposalChange(new ProposalId(proposalId), new ProposalChangeId(changeId));
        if (takenOut.IsFailure)
        {
            return takenOut.Error;
        }

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        Func<PercentageBase, string> baseNames = BudgetLineHandlers.BaseNames(budget);

        return before
            .Except(proposal!.Changes)
            .Where(change => change.Id.Value != changeId)
            .Select(change => ToDto(change, baseNames))
            .ToList();
    }

    /// <summary>
    /// Lists a year's proposals.
    /// </summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The proposals by name, or <see langword="null"/> when the year has no budget.</returns>
    public async Task<IReadOnlyList<ProposalDto>?> ListAsync(int year, CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);

        return budget?.Proposals
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Id.Value)
            .Select(proposal => ToDto(proposal, budget))
            .ToList();
    }

    private async Task<Result<ProposalChange, BudgetError>> StageOneAsync(
        BudgetAggregate budget,
        ProposalId id,
        StageProposalChangeRequest request,
        CancellationToken cancellationToken) => request.Kind switch
        {
            ProposalChangeKind.DatedChange => StageDatedChange(budget, id, request),
            ProposalChangeKind.EventAmount => StageEventAmount(budget, id, request),
            ProposalChangeKind.Override => StageOverride(budget, id, request),
            ProposalChangeKind.YearlyChange => StageYearlyChange(budget, id, request),
            ProposalChangeKind.SeasonalVariation => StageSeasonalVariation(budget, id, request),
            ProposalChangeKind.ConditionalChange => StageConditionalChange(budget, id, request),
            ProposalChangeKind.PayersChange => await StagePayersChangeAsync(budget, id, request, cancellationToken),
            ProposalChangeKind.RentalShareChange => await StageRentalShareAsync(budget, id, request, cancellationToken),
            ProposalChangeKind.PercentageChange => StagePercentage(budget, id, request),
            ProposalChangeKind.NewLine => await StageNewLineAsync(budget, id, request, cancellationToken),
            ProposalChangeKind.NewTrigger => StageNewTrigger(budget, id, request),
            ProposalChangeKind.TriggerChange => StageTriggerChange(budget, id, request),
            ProposalChangeKind.Removal => StageRemoval(budget, id, request),
            ProposalChangeKind.TriggeredPayers => await StageTriggeredPayersAsync(budget, id, request, cancellationToken),
            ProposalChangeKind.TriggeredRentalShare => await StageTriggeredRentalShareAsync(budget, id, request, cancellationToken),
            _ => new InvalidProposalChangeError(
                "A change is a datedChange, an eventAmount, an override, a yearlyChange, a seasonalVariation, a conditionalChange, a payersChange, a rentalShareChange, a percentageChange, a newLine, a newTrigger, a triggerChange, a removal, a triggeredPayers or a triggeredRentalShare.")
        };

    private Task<BudgetAggregate?> FindAsync(int year, CancellationToken cancellationToken) =>
        context.LoadBudgetAsync(year, cancellationToken);

    private Result<ProposalChange, BudgetError> StageDatedChange(
        BudgetAggregate budget,
        ProposalId proposalId,
        StageProposalChangeRequest request)
    {
        if (Missing(request) is { } missing)
        {
            return missing;
        }

        return budget.StageDatedChange(
            proposalId,
            new LineId(request.LineId!.Value),
            request.Month!.Value,
            Rand(request.Amount!.Value));
    }

    private Result<ProposalChange, BudgetError> StageEventAmount(
        BudgetAggregate budget,
        ProposalId proposalId,
        StageProposalChangeRequest request)
    {
        if (Missing(request) is { } missing)
        {
            return missing;
        }

        return budget.StageEventAmount(
            proposalId,
            new LineId(request.LineId!.Value),
            request.Month!.Value,
            Rand(request.Amount!.Value),
            BudgetCalendar.CurrentMonth(time.GetUtcNow()));
    }

    private Result<ProposalChange, BudgetError> StageOverride(
        BudgetAggregate budget,
        ProposalId proposalId,
        StageProposalChangeRequest request)
    {
        if (Missing(request) is { } missing)
        {
            return missing;
        }

        return budget.StageOverride(
            proposalId,
            new LineId(request.LineId!.Value),
            request.Month!.Value,
            Rand(request.Amount!.Value),
            BudgetCalendar.CurrentMonth(time.GetUtcNow()));
    }

    private Result<ProposalChange, BudgetError> StageYearlyChange(
        BudgetAggregate budget,
        ProposalId proposalId,
        StageProposalChangeRequest request)
    {
        if (request.LineId is not { } lineId)
        {
            return new InvalidProposalChangeError("A yearly change needs a lineId.");
        }

        if (request.Month is not { } month)
        {
            return new InvalidProposalChangeError("A yearly change needs a month.");
        }

        return budget.StageYearlyChange(
            proposalId,
            new LineId(lineId),
            month,
            request.Percent,
            request.Amount is { } amount ? Rand(amount) : null,
            BudgetCalendar.CurrentMonth(time.GetUtcNow()));
    }

    private Result<ProposalChange, BudgetError> StageSeasonalVariation(
        BudgetAggregate budget,
        ProposalId proposalId,
        StageProposalChangeRequest request)
    {
        if (request.LineId is not { } lineId)
        {
            return new InvalidProposalChangeError("A seasonal variation needs a lineId.");
        }

        return budget.StageSeasonalVariation(
            proposalId,
            new LineId(lineId),
            request.Months ?? [],
            request.Percent,
            request.Amount is { } amount ? Rand(amount) : null,
            BudgetCalendar.CurrentMonth(time.GetUtcNow()));
    }

    private static Result<ProposalChange, BudgetError> StageConditionalChange(
        BudgetAggregate budget,
        ProposalId proposalId,
        StageProposalChangeRequest request)
    {
        if (request.LineId is not { } lineId)
        {
            return new InvalidProposalChangeError("A conditional change needs a lineId.");
        }

        if (request.TriggerId is not { } triggerId)
        {
            return new InvalidProposalChangeError("A conditional change needs a triggerId.");
        }

        return budget.StageConditionalChange(
            proposalId,
            new LineId(lineId),
            new TriggerId(triggerId),
            request.Percent,
            request.Amount is { } amount ? Rand(amount) : null);
    }

    private async Task<Result<ProposalChange, BudgetError>> StagePayersChangeAsync(
        BudgetAggregate budget,
        ProposalId proposalId,
        StageProposalChangeRequest request,
        CancellationToken cancellationToken)
    {
        if (request.LineId is not { } lineId)
        {
            return new InvalidProposalChangeError("A who-pays change needs a lineId.");
        }

        if (request.Month is not { } month)
        {
            return new InvalidProposalChangeError("A who-pays change needs a month.");
        }

        List<Payer> payers = BudgetLineHandlers.ToPayers(request.Payers);

        return budget.StagePayersChange(
            proposalId,
            new LineId(lineId),
            month,
            payers,
            await lines.SignedInAsync(payers, null, cancellationToken));
    }

    private async Task<Result<ProposalChange, BudgetError>> StageRentalShareAsync(
        BudgetAggregate budget,
        ProposalId proposalId,
        StageProposalChangeRequest request,
        CancellationToken cancellationToken)
    {
        InvalidProposalChangeError? missing = request switch
        {
            { LineId: null } => new InvalidProposalChangeError("A rental share needs a lineId."),
            { Month: null } => new InvalidProposalChangeError("A rental share needs a month."),
            { RentalUnitId: null } => new InvalidProposalChangeError("A rental share needs a rentalUnitId."),
            { Percent: null } => new InvalidProposalChangeError("A rental share needs a percent."),
            _ => null
        };
        if (missing is not null)
        {
            return missing;
        }

        RentalUnitId unitId = new(request.RentalUnitId!.Value);

        return budget.StageRentalShare(
            proposalId,
            new LineId(request.LineId!.Value),
            unitId,
            request.Month!.Value,
            request.Percent!.Value,
            BudgetCalendar.CurrentMonth(time.GetUtcNow()),
            await ExistingUnitsAsync(unitId, cancellationToken));
    }

    private async Task<Result<ProposalChange, BudgetError>> StageTriggeredPayersAsync(
        BudgetAggregate budget,
        ProposalId proposalId,
        StageProposalChangeRequest request,
        CancellationToken cancellationToken)
    {
        if (request.LineId is not { } lineId)
        {
            return new InvalidProposalChangeError("A who-pays change that follows a trigger needs a lineId.");
        }

        if (request.TriggerId is not { } triggerId)
        {
            return new InvalidProposalChangeError("A who-pays change that follows a trigger needs a triggerId.");
        }

        List<Payer> payers = BudgetLineHandlers.ToPayers(request.Payers);

        return budget.StageTriggeredPayers(
            proposalId,
            new LineId(lineId),
            new TriggerId(triggerId),
            payers,
            await lines.SignedInAsync(payers, null, cancellationToken));
    }

    private async Task<Result<ProposalChange, BudgetError>> StageTriggeredRentalShareAsync(
        BudgetAggregate budget,
        ProposalId proposalId,
        StageProposalChangeRequest request,
        CancellationToken cancellationToken)
    {
        InvalidProposalChangeError? missing = request switch
        {
            { LineId: null } => new InvalidProposalChangeError("A rental share that follows a trigger needs a lineId."),
            { TriggerId: null } => new InvalidProposalChangeError("A rental share that follows a trigger needs a triggerId."),
            { RentalUnitId: null } => new InvalidProposalChangeError("A rental share that follows a trigger needs a rentalUnitId."),
            { Percent: null } => new InvalidProposalChangeError("A rental share that follows a trigger needs a percent."),
            _ => null
        };
        if (missing is not null)
        {
            return missing;
        }

        RentalUnitId unitId = new(request.RentalUnitId!.Value);

        return budget.StageTriggeredRentalShare(
            proposalId,
            new LineId(request.LineId!.Value),
            new TriggerId(request.TriggerId!.Value),
            unitId,
            request.Percent!.Value,
            BudgetCalendar.CurrentMonth(time.GetUtcNow()),
            await ExistingUnitsAsync(unitId, cancellationToken));
    }

    private async Task<HashSet<RentalUnitId>> ExistingUnitsAsync(RentalUnitId unitId, CancellationToken cancellationToken) =>
        await context.RentalUnits.AsNoTracking().AnyAsync(unit => unit.Id == unitId, cancellationToken) ? [unitId] : [];

    private static Result<ProposalChange, BudgetError> StagePercentage(
        BudgetAggregate budget,
        ProposalId proposalId,
        StageProposalChangeRequest request)
    {
        if (request.LineId is not { } lineId)
        {
            return new InvalidProposalChangeError("A percentage needs a lineId.");
        }

        if (request.Percentage is null)
        {
            return new InvalidProposalChangeError("A percentage needs a percentage, or null to clear the line's.");
        }

        Result<PercentageChange?, BudgetError> percentage = PercentageValue.ChangeFor(request.Percentage);

        return percentage.IsFailure
            ? percentage.Error
            : budget.StagePercentage(proposalId, new LineId(lineId), percentage.Value!.Value.Value);
    }

    private async Task<Result<ProposalChange, BudgetError>> StageNewLineAsync(
        BudgetAggregate budget,
        ProposalId proposalId,
        StageProposalChangeRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Line is not { } line)
        {
            return new InvalidProposalChangeError("A new line needs a line.");
        }

        Result<Beneficiary, BudgetError> beneficiary = BudgetLineHandlers.Choose(line.Beneficiary);
        if (beneficiary.IsFailure)
        {
            return beneficiary.Error;
        }

        List<Payer> payers = BudgetLineHandlers.ToPayers(line.Payers);

        return budget.StageNewLine(
            proposalId,
            new NewLine(
                new CategoryId(line.CategoryId),
                line.Name,
                line.Direction,
                line.LineType,
                payers,
                beneficiary.Value,
                line.CanBeCut,
                line.RentalUnitId is { } unit ? new RentalUnitId(unit) : null,
                true,
                line.PayslipId is { } payslip ? new PayslipId(payslip) : null,
                line.PayslipKind),
            await lines.SignedInAsync(payers, beneficiary.Value, cancellationToken),
            await lines.ExistingAsync(beneficiary.Value, cancellationToken));
    }

    private Result<ProposalChange, BudgetError> StageNewTrigger(
        BudgetAggregate budget,
        ProposalId proposalId,
        StageProposalChangeRequest request) => request.Month is { } month
            ? budget.StageNewTrigger(proposalId, request.Name, month, BudgetCalendar.CurrentMonth(time.GetUtcNow()))
            : new InvalidProposalChangeError("A new trigger needs a month.");

    private Result<ProposalChange, BudgetError> StageTriggerChange(
        BudgetAggregate budget,
        ProposalId proposalId,
        StageProposalChangeRequest request) => request.TriggerId is { } triggerId
            ? budget.StageTriggerChange(
                proposalId,
                new TriggerId(triggerId),
                request.Name,
                request.Month,
                BudgetCalendar.CurrentMonth(time.GetUtcNow()))
            : new InvalidProposalChangeError("A trigger change needs a triggerId.");

    private Result<ProposalChange, BudgetError> StageRemoval(
        BudgetAggregate budget,
        ProposalId proposalId,
        StageProposalChangeRequest request)
    {
        if (request.LineId is not { } lineId)
        {
            return new InvalidProposalChangeError("A removal needs a lineId.");
        }

        if (request.Removes is not { Kind: { } kind } removes)
        {
            return new InvalidProposalChangeError("A removal needs what it removes, with its kind.");
        }

        return budget.StageRemoval(
            proposalId,
            new LineId(lineId),
            new RemovedChange(kind, removes.Month, removes.Id),
            BudgetCalendar.CurrentMonth(time.GetUtcNow()));
    }

    // What a dated change, an event amount or an override needs that the request left out
    private static InvalidProposalChangeError? Missing(StageProposalChangeRequest request) =>
        request switch
        {
            { LineId: null } => new InvalidProposalChangeError("A change needs a lineId."),
            { Month: null } => new InvalidProposalChangeError("A change needs a month."),
            { Amount: null } => new InvalidProposalChangeError("A change needs an amount."),
            _ => null
        };

    // The new values a request gives a change. Those of a new line are in its line, as when it was staged
    private static Result<ProposalChangeEdit, BudgetError> ToEdit(EditProposalChangeRequest request, ProposalChangeKind? kind)
    {
        if (request.Line is not null && kind is not (null or ProposalChangeKind.NewLine))
        {
            return new InvalidProposalChangeError("Only a newLine has a line to edit.");
        }

        if (kind == ProposalChangeKind.NewLine && request with { Line = null } != new EditProposalChangeRequest())
        {
            return new InvalidProposalChangeError("Give the new values of a newLine in its line: name, lineType, payers or beneficiary.");
        }

        Result<PercentageChange?, BudgetError> percentage = PercentageValue.ChangeFor(request.Percentage);
        if (percentage.IsFailure)
        {
            return percentage.Error;
        }

        Beneficiary? beneficiary = null;
        if (request.Line?.Beneficiary is { } chosen)
        {
            Result<Beneficiary, BudgetError> choice = BudgetLineHandlers.Choose(chosen);
            if (choice.IsFailure)
            {
                return choice.Error;
            }

            beneficiary = choice.Value;
        }

        IReadOnlyList<PayerDto>? payers = request.Line?.Payers ?? request.Payers;

        return new ProposalChangeEdit(
            request.Month,
            request.Amount is { } amount ? Rand(amount) : null,
            request.Percent,
            request.TriggerId is { } triggerId ? new TriggerId(triggerId) : null,
            payers is null ? null : BudgetLineHandlers.ToPayers(payers),
            request.Months,
            request.RentalUnitId is { } unitId ? new RentalUnitId(unitId) : null,
            percentage.Value,
            request.Line?.Name ?? request.Name,
            request.Line?.LineType,
            beneficiary);
    }

    private static Money Rand(decimal amount) => Money.Create(amount, PlanCalculator.Currency).Value;

    private static ProposalDto ToDto(Proposal proposal, BudgetAggregate budget)
    {
        Func<PercentageBase, string> baseNames = BudgetLineHandlers.BaseNames(budget);

        return new(
            proposal.Id.Value,
            proposal.Name,
            [.. proposal.Changes.Select(change => ToDto(change, baseNames))],
            proposal.Trigger is { } trigger
                ? new SuggestionDto(
                    trigger,
                    proposal.SuggestedLineId!.Value.Value,
                    proposal.Band ?? VarianceBand.NotKnown,
                    proposal.Reason ?? string.Empty,
                    proposal.WorkedOn)
                : null);
    }

    private static ProposalChangeDto ToDto(ProposalChange change, Func<PercentageBase, string> baseNames) => new(
        change.Id.Value,
        change.Kind,
        change.Target?.Value,
        change.Kind == ProposalChangeKind.Removal ? null : change.Month,
        change.Amount?.Amount,
        change.Percent,
        (change.NewTriggerId ?? change.TriggerId)?.Value,
        change.Kind == ProposalChangeKind.NewLine ? ToProposedLine(change) : null,
        change.Kind is ProposalChangeKind.PayersChange or ProposalChangeKind.TriggeredPayers
            ? [.. change.Payers.Select(payer => new PayerDto(payer.UserId.Value, payer.Percent))]
            : null,
        change.Months,
        change.RentalUnitId?.Value,
        BudgetLineHandlers.ToDto(change.Percentage, baseNames),
        change.TriggerName,
        change.Removes is { } removes ? new RemovedChangeDto(removes.Kind, removes.Month, removes.Id) : null);

    private static ProposedLineDto ToProposedLine(ProposalChange change) => new(
        change.CategoryId!.Value.Value,
        change.LineName!,
        change.Direction!.Value,
        change.LineType!.Value,
        [.. change.Payers.Select(payer => new PayerDto(payer.UserId.Value, payer.Percent))],
        new BeneficiaryDto(
            change.BeneficiaryMemberId?.Value,
            change.BeneficiaryTagId?.Value,
            change.BeneficiaryKind == BeneficiaryKind.Household),
        change.CanBeCut);
}
