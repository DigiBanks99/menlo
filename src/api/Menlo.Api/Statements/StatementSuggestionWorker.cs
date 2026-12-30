using Menlo.AI.Interfaces;
using Menlo.Api.Budget;
using Menlo.Api.Receipts;
using Menlo.Api.Ui.Shared;
using Menlo.Application.Budget;
using Menlo.Application.Statements;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Statements.Entities;
using Menlo.Lib.Statements.Enums;
using Menlo.Lib.Statements.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Menlo.Api.Statements;

/// <summary>
/// How often the suggestion worker looks for work, bound from <c>Menlo:Statements:Suggesting</c>.
/// </summary>
public sealed class StatementSuggestionOptions
{
    public const string SectionName = "Menlo:Statements:Suggesting";

    /// <summary>How long the worker waits before looking again when no statement needs suggestions.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long the worker waits before trying again when the model is down, and before it looks again at a statement whose
    /// budget has no lines to offer yet.
    /// </summary>
    public TimeSpan RetryInterval { get; init; } = TimeSpan.FromMinutes(1);
}

/// <summary>
/// Asks the agent for a line for each merchant on a statement that the household hasn't decided about before. It runs in
/// the background, oldest statement first, because a call can take minutes, and the review never waits for it. It only
/// runs while <c>Features:Budget</c> is on.
/// </summary>
/// <remarks>
/// <para>
/// Every pass works out what is still new, so a merchant the member decided meanwhile isn't asked about, and what one call
/// answered is saved before the next. No database connection is held while the model answers.
/// </para>
/// <para>
/// When the model can't be reached the statement stays waiting and the worker tries again after
/// <see cref="StatementSuggestionOptions.RetryInterval"/>. A call that runs out of time is tried once more, and the second
/// time ends the suggestions for that statement. Merchants, lines and replies are never logged.
/// </para>
/// </remarks>
public sealed class StatementSuggestionWorker(
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    IOptions<StatementSuggestionOptions> options,
    TimeProvider timeProvider,
    ReceiptEvents events,
    ILogger<StatementSuggestionWorker> logger) : BackgroundService
{
    // The statements whose budget had no lines to offer, and when to look at them again
    private readonly Dictionary<StatementId, DateTimeOffset> _later = [];

    /// <summary>One call to make: the merchants, the rows each stands for, and the lines they may go on.</summary>
    private sealed record Question(StatementId Statement, IReadOnlyList<string> Merchants, IReadOnlyList<int[]> Rows, IReadOnlyList<LineOption> Lines);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        StatementSuggestionOptions settings = options.Value;

        while (!stoppingToken.IsCancellationRequested)
        {
            TimeSpan wait = settings.PollInterval;
            try
            {
                if (configuration.GetValue(PageContext.BudgetFeatureFlag, defaultValue: false)
                    && await FindQuestionAsync(settings, stoppingToken) is { } question)
                {
                    wait = await AskAsync(question, stoppingToken) ? TimeSpan.Zero : settings.RetryInterval;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.SuggestingLinesFailed(ex, settings.RetryInterval);
                wait = settings.RetryInterval;
            }

            try
            {
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait, timeProvider, stoppingToken);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    // The next call to make. Statements with nothing left to ask about are finished on the way
    private async Task<Question?> FindQuestionAsync(StatementSuggestionOptions settings, CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        IStatementContext statements = scope.ServiceProvider.GetRequiredService<IStatementContext>();
        StatementReviewer reviewer = scope.ServiceProvider.GetRequiredService<StatementReviewer>();
        IBudgetContext budgets = scope.ServiceProvider.GetRequiredService<IBudgetContext>();

        List<StatementId> waiting = await statements.Statements
            .Where(statement => statement.Suggestions == StatementSuggestions.Waiting
                                && statement.FirstDay != null
                                && statement.Rows.Any(row => row.IsRead && row.Decision == StatementRowDecision.Undecided))
            .OrderBy(statement => statement.UploadedAt)
            .Select(statement => statement.Id)
            .ToListAsync(cancellationToken);
        foreach (StatementId gone in _later.Keys.Except(waiting).ToList())
        {
            _later.Remove(gone);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        foreach (StatementId id in waiting.Where(id => !_later.TryGetValue(id, out DateTimeOffset until) || until <= now))
        {
            Statement? statement = await statements.Statements.AsNoTracking().Include(s => s.Rows).SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
            if (statement is null)
            {
                continue;
            }

            StatementReview review = await reviewer.ReviewAsync(statement, cancellationToken);
            List<IGrouping<(int Year, PaymentKind Kind), StatementRowReview>> asks =
            [
                .. review.Rows
                    .Where(row => row.IsNewMerchant)
                    .GroupBy(row => (row.Row.Date!.Value.Year, StatementReviewer.UsualKind(statement.Layout, row.Row)))
            ];
            if (asks.Count == 0)
            {
                await ChangeAsync(id, changed => changed.FinishSuggesting(), cancellationToken);
                continue;
            }

            foreach (IGrouping<(int Year, PaymentKind Kind), StatementRowReview> rows in asks)
            {
                IReadOnlyList<LineOption> lines = await budgets.LoadBudgetAsync(rows.Key.Year, cancellationToken) is { } budget
                    ? LineOptions.LinesOf(budget, line => line.TakesPayments && (line.Direction == LineDirection.Income) == (rows.Key.Kind == PaymentKind.IncomePayment))
                    : [];
                if (lines.Count > 0)
                {
                    List<IGrouping<MerchantKey, StatementRow>> merchants =
                        [.. rows.Select(row => row.Row).GroupBy(row => row.Merchant!).Take(IMerchantMapper.MaxMerchants)];

                    return new Question(
                        id,
                        [.. merchants.Select(merchant => merchant.First().Text)],
                        [.. merchants.Select(merchant => merchant.Select(row => row.Position).ToArray())],
                        lines);
                }
            }

            _later[id] = now + settings.RetryInterval;
        }

        return null;
    }

    // Whether to look for the next question straight away
    private async Task<bool> AskAsync(Question question, CancellationToken cancellationToken)
    {
        IReadOnlyList<LineId?> lines;
        try
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            lines = await scope.ServiceProvider.GetRequiredService<IMerchantMapper>().MapAsync(question.Merchants, question.Lines, cancellationToken);
        }
        catch (TimeoutException)
        {
            logger.SuggestingLinesTimedOut(question.Statement.Value);
            await ChangeAsync(question.Statement, statement => statement.TimeOutSuggesting(), cancellationToken);
            return true;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // The model is down, or the call failed: it doesn't count, and the statement waits for the model
            logger.ModelSuggestedNoLines(ex, question.Statement.Value);
            return false;
        }

        Dictionary<int, LineId?> suggested = question.Rows
            .Zip(lines, (rows, line) => rows.Select(row => (row, line)))
            .SelectMany(rows => rows)
            .ToDictionary(row => row.row, row => row.line);
        await ChangeAsync(question.Statement, statement => statement.Suggest(suggested), cancellationToken);
        logger.MerchantsAskedAbout(question.Merchants.Count, question.Statement.Value);
        return true;
    }

    // The member may save while the model answers, so the change is made on the statement as it is now, and made again when
    // they save in between. A discarded statement is let go
    private async Task ChangeAsync(StatementId id, Action<Statement> change, CancellationToken cancellationToken)
    {
        while (true)
        {
            await using AsyncServiceScope scope = scopes.CreateAsyncScope();
            IStatementContext statements = scope.ServiceProvider.GetRequiredService<IStatementContext>();
            Statement? statement = await statements.Statements.Include(s => s.Rows).SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
            if (statement is null)
            {
                return;
            }

            change(statement);
            try
            {
                await statements.SaveChangesAsync(cancellationToken);
                events.Changed();
                return;
            }
            catch (DbUpdateException exception) when (StatementConflicts.IsConflict(exception))
            {
                logger.StatementChangedWhileSuggesting(id.Value);
            }
        }
    }
}

internal static partial class StatementSuggestionLog
{
    [LoggerMessage(LogLevel.Error, "Suggesting lines for a statement failed. Trying again in {Interval}.")]
    public static partial void SuggestingLinesFailed(this ILogger logger, Exception exception, TimeSpan interval);

    [LoggerMessage(LogLevel.Warning, "Suggesting lines for statement {StatementId} ran out of time.")]
    public static partial void SuggestingLinesTimedOut(this ILogger logger, Guid statementId);

    [LoggerMessage(LogLevel.Warning, "The model couldn't suggest lines for statement {StatementId}. Trying again later.")]
    public static partial void ModelSuggestedNoLines(this ILogger logger, Exception exception, Guid statementId);

    [LoggerMessage(LogLevel.Information, "Asked about {Count} merchants of statement {StatementId}.")]
    public static partial void MerchantsAskedAbout(this ILogger logger, int count, Guid statementId);

    [LoggerMessage(LogLevel.Information, "Statement {StatementId} changed while lines were suggested for it.")]
    public static partial void StatementChangedWhileSuggesting(this ILogger logger, Guid statementId);
}
