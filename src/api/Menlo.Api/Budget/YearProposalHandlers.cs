using CSharpFunctionalExtensions;
using Menlo.AI.Analysis;
using Menlo.AI.Proposals;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Errors;

namespace Menlo.Api.Budget;

/// <summary>
/// Passes 2 and 3 of the agent for a year: the analysis agent works out where the budget stands, and the proposal agent
/// builds candidates from that analysis through the check. What comes out are the checked candidates, the outcomes
/// that are left to be decided on.
/// </summary>
public sealed class YearProposalHandlers(YearAnalysisHandlers analysis, AnalysisAgent analyst, ProposalAgent proposer)
{
    /// <summary>
    /// Finds the problems in a year without the model: the nets that go below zero in an open month. They are what waits
    /// when the model passes can't be done.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The problems, which may be none, or why there are none: the year has no budget.</returns>
    public async Task<Result<IReadOnlyList<QueuedProblem>, BudgetError>> ReadProblemsAsync(int year, CancellationToken cancellationToken)
    {
        Result<YearAnalysisInput, BudgetError> input = await analysis.ReadInputAsync(year, cancellationToken);
        if (input.IsFailure)
        {
            return input.Error;
        }

        return Result.Success<IReadOnlyList<QueuedProblem>, BudgetError>(
            QueuedProblem.From(YearNets.Read(input.Value.Budget, input.Value.CurrentMonth, input.Value.MemberActuals, input.Value.Members)));
    }

    /// <summary>
    /// Analyses a year and builds candidates from the analysis.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The candidates the check accepted, which may be none, or why there are none: the year has no budget, or a
    /// model pass failed, in which case the problems wait for the next run.</returns>
    public async Task<Result<IReadOnlyList<CheckedCandidate>, BudgetError>> ProposeAsync(int year, CancellationToken cancellationToken)
    {
        Result<YearAnalysisInput, BudgetError> input = await analysis.ReadInputAsync(year, cancellationToken);
        if (input.IsFailure)
        {
            return input.Error;
        }

        Result<YearAnalysis, ModelPassError> analysed = await analyst.AnalyseAsync(input.Value, cancellationToken);
        if (analysed.IsFailure)
        {
            return analysed.Error;
        }

        Result<IReadOnlyList<CheckedCandidate>, ModelPassError> proposed =
            await proposer.ProposeAsync(new ProposalAgentInput(input.Value, analysed.Value), cancellationToken);

        return proposed.IsSuccess ? Result.Success<IReadOnlyList<CheckedCandidate>, BudgetError>(proposed.Value) : proposed.Error;
    }
}
