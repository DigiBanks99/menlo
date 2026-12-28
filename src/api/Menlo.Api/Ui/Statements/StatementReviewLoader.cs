using Menlo.Api.Budget;
using Menlo.Api.Statements;
using Menlo.Api.Ui.Budgets;
using Menlo.Api.Ui.Shared;
using Menlo.Application.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Statements.Entities;
using Menlo.Lib.Statements.Enums;
using Menlo.Lib.Statements.ValueObjects;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;
using System.Globalization;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Ui.Statements;

/// <summary>
/// Puts a statement's review in words: whose money it is, the names of the lines, and what each row still needs.
/// </summary>
public sealed class StatementReviewLoader(MemberHandlers members, BudgetPlanHandlers plans, IBudgetContext budgets)
{
    /// <summary>The statement's page.</summary>
    /// <param name="review">The review.</param>
    /// <param name="query">The page's address, which says what rows to show.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="refused">Why a confirm was refused, or null.</param>
    public async Task<StatementPageModel> PageAsync(
        StatementReview review,
        StatementQuery query,
        CancellationToken cancellationToken,
        StatementRowsRefusedError? refused = null)
    {
        Words words = await ReadWordsAsync(review, cancellationToken);
        Statement statement = review.Statement;
        Guid id = statement.Id.Value;
        List<StatementRow> decided = [.. statement.Rows.Where(row => row.IsDecided)];

        // A refused confirm shows the rows it is about, whatever was shown before
        IEnumerable<StatementRowReview> shown = refused is null
            ? review.Rows.Where(row => query.Show switch
            {
                StatementRowsShown.Attention => row.NeedsAttention,
                StatementRowsShown.Decided => row.Row.IsDecided && row.Row.Decision != StatementRowDecision.AlreadyImported,
                _ => !row.Row.IsDecided
            })
            : review.Rows.Where(row => !row.Row.IsDecided).OrderByDescending(row => refused.Rows.ContainsKey(row.Row.Position));

        return new StatementPageModel(
            query.Url(),
            words.Member(statement.MemberId.Value),
            StatementsPresentation.Layout(statement.Layout),
            StatementsPresentation.Period(statement.FirstDay, statement.LastDay),
            statement.HasPeriod ? null : new StatementPeriodFormModel(StatementsUrls.Period(id), null, null, FormErrors.None),
            StatementsPresentation.UnreadRows(statement.Rows.Count(row => row is { IsRead: false, IsDecided: false })),
            statement.Rows.Any(row => row is { BalanceFollows: false, IsDecided: false }),
            refused?.Message,
            BudgetGaps(review, words),
            Suggesting(review, words),
            statement.HasPeriod && !statement.IsFinished ? Bar(review) : null,
            StatementsPresentation.Decided(
                decided.Count(row => row.Decision == StatementRowDecision.Payment),
                decided.Count(row => row.Decision == StatementRowDecision.Matched),
                decided.Count(row => row is { Decision: StatementRowDecision.NotAPayment, IsRead: true }),
                decided.Count(row => row.Decision == StatementRowDecision.AlreadyImported)),
            statement.IsFinished,
            statement is { IsFinished: true, FirstDay: { } firstDay } ? StatementsUrls.NotFound(firstDay.Year, StatementsUrls.Statement(id)) : null,
            query.Show.ToString(),
            [
                Filter(StatementRowsShown.Waiting, "To decide"),
                Filter(StatementRowsShown.Attention, "Needs you"),
                Filter(StatementRowsShown.Decided, "Decided")
            ],
            [.. shown.Select(row => Row(review, row, words, refused?.Rows.GetValueOrDefault(row.Row.Position)))],
            query.Show switch
            {
                StatementRowsShown.Attention => "No rows need you.",
                StatementRowsShown.Decided => "No rows are decided yet.",
                _ => "No rows left to decide."
            },
            statement.CanBeDiscarded ? StatementsUrls.Discard(id) : null);

        MnlSegment Filter(StatementRowsShown show, string label) => new(show.ToString(), label, (query with { Show = show }).Url());
    }

    /// <summary>One row, or null when there is no such row.</summary>
    /// <param name="review">The review.</param>
    /// <param name="position">The row's place on the statement.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="problem">Why a choice for it was refused, or null.</param>
    public async Task<StatementRowModel?> RowAsync(StatementReview review, int position, CancellationToken cancellationToken, string? problem = null) =>
        review.Row(position) is { } row ? Row(review, row, await ReadWordsAsync(review, cancellationToken), problem) : null;

    /// <summary>
    /// The form for a row, as it stands or as it was sent. Null when the row can't be changed.
    /// </summary>
    /// <param name="review">The review.</param>
    /// <param name="position">The row's place on the statement.</param>
    /// <param name="submitted">What was sent, or null to fill the form in from the row's choice.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    public async Task<StatementRowFormModel?> FormAsync(
        StatementReview review,
        int position,
        IFormCollection? submitted,
        CancellationToken cancellationToken)
    {
        if (review.Row(position) is not { Choice: { } choice } row)
        {
            return null;
        }

        Words words = await ReadWordsAsync(review, cancellationToken);
        Guid id = review.Statement.Id.Value;
        StatementRowChoice.Payment payment = choice as StatementRowChoice.Payment ?? StatementReviewer.UsualPayment(review.Statement.Layout, row.Row);
        string what = choice switch
        {
            StatementRowChoice.SameAs same => StatementRowFormModel.SameValue(same.PaymentId.Value),
            StatementRowChoice.NotAPayment => StatementRowFormModel.NotAPaymentValue,
            _ => StatementRowFormModel.PaymentValue
        };
        List<BudgetPaymentSplitInput> splits =
        [
            .. payment.Splits.Select(split => new BudgetPaymentSplitInput(
                Words.ValueOf(split),
                payment.Splits.Count > 1 ? split.Amount.Amount.ToString("0.00", CultureInfo.InvariantCulture) : string.Empty))
        ];

        // A row's own buttons send only what they change, so what they leave out stays as it was
        if (submitted?.ContainsKey(StatementRowFormModel.TargetField) == true)
        {
            string[] amounts = [.. submitted[StatementRowFormModel.AmountField].Select(value => value ?? string.Empty)];
            splits =
            [
                .. submitted[StatementRowFormModel.TargetField].Select((target, index) =>
                    new BudgetPaymentSplitInput(target ?? string.Empty, index < amounts.Length ? amounts[index] : string.Empty))
            ];
        }

        if (splits.Count == 0)
        {
            splits.Add(new BudgetPaymentSplitInput(string.Empty, string.Empty));
        }

        return new StatementRowFormModel(
            Row(review, row, words, null),
            Sent(StatementRowFormModel.WhatField, what),
            [
                new MnlOption(StatementRowFormModel.PaymentValue, "A payment to record"),
                .. row.Matches.Select(match => new MnlOption(StatementRowFormModel.SameValue(match.Id.Value), words.Same(match))),
                new MnlOption(StatementRowFormModel.NotAPaymentValue, "Not a payment")
            ],
            Sent(StatementRowFormModel.KindField, payment.Kind.ToString()),
            Sent(StatementRowFormModel.NoteField, payment.Note ?? string.Empty),
            splits,
            words.Targets(row.Row.Date!.Value.Year),
            StatementsUrls.RowForm(id, position),
            StatementsUrls.Row(id, position),
            FormErrors.None);

        string Sent(string field, string otherwise) => submitted?.ContainsKey(field) == true ? submitted[field].ToString() : otherwise;
    }

    /// <summary>The lines the agent has suggested for rows that were shown without one, and whether more are coming.</summary>
    /// <param name="review">The review.</param>
    /// <param name="waiting">The places of the rows that were shown waiting.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    public async Task<StatementSuggestedModel> SuggestedAsync(StatementReview review, IReadOnlyCollection<int> waiting, CancellationToken cancellationToken)
    {
        Words words = await ReadWordsAsync(review, cancellationToken);

        return new StatementSuggestedModel(
            Suggesting(review, words),
            [
                .. review.Rows
                    .Where(row => waiting.Contains(row.Row.Position) && row.Source == StatementChoiceSource.Suggested)
                    .Select(row => Row(review, row, words, null) with { IsOutOfBand = true })
            ],
            Bar(review) with { IsOutOfBand = true });
    }

    /// <summary>What confirming does.</summary>
    public static StatementBarModel Bar(StatementReview review) => new(
        review.Statement.Version.ToString(CultureInfo.InvariantCulture),
        review.Token,
        StatementsUrls.Confirm(review.Statement.Id.Value),
        StatementsPresentation.Confirm(review.ToRecord, review.ToMatch, review.ToLeaveOut, review.Suggested),
        StatementsPresentation.Left(review.Rows.Count(row => !row.Row.IsDecided && !row.IsReady)));

    // Rows that have no line to go on aren't waiting for the agent but for the budget
    private static StatementSuggestingModel? Suggesting(StatementReview review, Words words) => review.Statement.Suggestions switch
    {
        StatementSuggestions.Waiting when review.Rows.Any(row => IsWaiting(review, row, words)) =>
            new StatementSuggestingModel(StatementsPresentation.LookingForLines, StatementsUrls.Suggestions(review.Statement.Id.Value)),
        StatementSuggestions.Failed when review.Rows.Any(row => row.IsNewMerchant) =>
            new StatementSuggestingModel(StatementsPresentation.NoSuggestions, null),
        _ => null
    };

    private static bool IsWaiting(StatementReview review, StatementRowReview row, Words words) =>
        review.Statement.Suggestions == StatementSuggestions.Waiting
        && row is { IsNewMerchant: true, Choice: StatementRowChoice.Payment payment }
        && StatementRowFormModel.OptionsOf(words.Targets(row.Row.Date!.Value.Year), payment.Kind.ToString()).Count > 0;

    // One message for each year, however many rows wait for it
    private static IReadOnlyList<StatementBudgetGap> BudgetGaps(StatementReview review, Words words) =>
    [
        .. review.Rows
            .Where(row => row is { IsReady: false, Row: { IsDecided: false, Date: not null }, Choice: StatementRowChoice.Payment payment }
                          && StatementRowFormModel.OptionsOf(words.Targets(row.Row.Date.Value.Year), payment.Kind.ToString()).Count == 0)
            .GroupBy(row => (row.Row.Date!.Value.Year, row.HasBudget, IsIncome: row.HasBudget && ((StatementRowChoice.Payment)row.Choice!).Kind == PaymentKind.IncomePayment))
            .OrderBy(rows => rows.Key)
            .Select(rows => new StatementBudgetGap(
                StatementsPresentation.BudgetGap(rows.Key.Year, rows.Key.HasBudget, rows.Key.IsIncome, rows.Count()),
                StatementsPresentation.OpenBudget(rows.Key.Year),
                StatementsUrls.Budget(rows.Key.Year)))
    ];

    private static StatementRowModel Row(StatementReview review, StatementRowReview reviewed, Words words, string? problem)
    {
        StatementRow row = reviewed.Row;
        Guid id = review.Statement.Id.Value;
        bool canChange = reviewed.Choice is not null;
        bool needsLine = canChange && !reviewed.IsReady;
        bool isSuggested = reviewed.Source == StatementChoiceSource.Suggested;
        int year = row.Date?.Year ?? 0;
        StatementRowChoice.Payment? payment = reviewed.Choice as StatementRowChoice.Payment ?? (row.IsDecided ? row.Payment : null);

        List<StatementQuickChoice> quick = [];
        if (needsLine || isSuggested)
        {
            quick.AddRange(reviewed.Matches.Select(match => new StatementQuickChoice(
                words.Same(match),
                StatementRowFormModel.ValuesOf(StatementRowFormModel.SameValue(match.Id.Value)))));
            quick.Add(new StatementQuickChoice("Not a payment", StatementRowFormModel.ValuesOf(StatementRowFormModel.NotAPaymentValue)));
        }

        return new StatementRowModel(
            row.Position,
            StatementsPresentation.RowDate(row),
            row.Text.Length > 0 ? row.Text : "No description",
            row.Amount is { } amount ? MoneyFormat.Rand(amount.Amount) : string.Empty,
            row.Direction == StatementDirection.MoneyIn,
            !row.IsRead,
            row.BalanceFollows == false,
            row.IsDecided ? Decided() : isSuggested ? null : Outcome(),
            reviewed.Source switch
            {
                StatementChoiceSource.TypedPayment => "Already typed in",
                StatementChoiceSource.OwnAccounts => "Between your own accounts",
                StatementChoiceSource.Earlier when reviewed.IsReady => "Same as last time",
                _ => null
            },
            payment is { Note: { } note } && note != row.Text ? note : null,
            problem ?? (needsLine && !reviewed.HasBudget
                ? $"{year.ToString(CultureInfo.InvariantCulture)} has no budget yet. This row waits until it has one."
                : null),
            (needsLine || isSuggested) && payment is not null ? StatementRowFormModel.OptionsOf(words.Targets(year), payment.Kind.ToString()) : [],
            isSuggested ? Words.ValueOf(payment!.Splits[0]) : null,
            IsWaiting(review, reviewed, words),
            quick,
            StatementsUrls.Row(id, row.Position),
            canChange && reviewed.HasBudget || reviewed.IsReady ? StatementsUrls.RowForm(id, row.Position) : null,
            row is { IsRead: false, IsDecided: false } ? StatementsUrls.RowSeen(id, row.Position) : null);

        string? Outcome() => reviewed.Choice switch
        {
            StatementRowChoice.SameAs same => words.Same(reviewed.Matches.Single(match => match.Id == same.PaymentId)),
            StatementRowChoice.NotAPayment => "Not a payment",
            StatementRowChoice.Payment { Splits.Count: > 0 } chosen => words.Places(chosen, year),
            _ => null
        };

        string Decided() => row switch
        {
            { IsRead: false } => "Seen",
            { Decision: StatementRowDecision.Matched, Payment: { } matched } => $"Already typed in, on {words.Places(matched, year)}",
            { Payment: { } recorded } => words.Places(recorded, year),
            _ => "Not a payment"
        };
    }

    private async Task<Words> ReadWordsAsync(StatementReview review, CancellationToken cancellationToken)
    {
        IReadOnlyList<MemberDto> people = await members.ListAsync(cancellationToken);
        Dictionary<int, IReadOnlyList<BudgetPaymentTarget>> targets = [];
        foreach (int year in review.Rows
            .SelectMany(row => row.Matches.Select(match => match.Date.Year).Append(row.Row.Date?.Year ?? 0))
            .Where(year => year > 0)
            .Distinct())
        {
            if (await budgets.LoadBudgetAsync(year, cancellationToken) is { } budget && await plans.GetAsync(year, cancellationToken) is { } plan)
            {
                targets[year] = [.. BudgetPaymentsLoader.TargetsOf(plan).Where(target => !target.IsLine || TakesPayments(budget, target))];
            }
        }

        return new Words(people, targets);
    }

    // A payslip's earnings and deductions aren't paid on their own: its net pay is
    private static bool TakesPayments(BudgetAggregate budget, BudgetPaymentTarget target) =>
        budget.Lines.Any(line => line.TakesPayments && BudgetPaymentTarget.LineValue(line.Id.Value) == target.Value);

    /// <summary>The names of the members, lines and categories a statement's rows are about.</summary>
    private sealed class Words(IReadOnlyList<MemberDto> members, Dictionary<int, IReadOnlyList<BudgetPaymentTarget>> targets)
    {
        public string Member(Guid id) => StatementsPresentation.Member(members, id);

        public IReadOnlyList<BudgetPaymentTarget> Targets(int year) => targets.GetValueOrDefault(year) ?? [];

        public string Same(TypedPayment match) =>
            $"Same as {StatementsPresentation.ShortDate(match.Date)}, {Member(match.MemberId.Value)}, on {Places(match.Payment, match.Date.Year)}";

        public string Places(StatementRowChoice.Payment payment, int year)
        {
            string places = string.Join(" and ", payment.Splits.Select(split => Place(split, year)).Distinct());

            return payment.Kind == PaymentKind.Refund ? $"{places}, as a refund" : places;
        }

        public static string ValueOf(StatementRowTarget split) => split.LineId is { } line
            ? BudgetPaymentTarget.LineValue(line.Value)
            : BudgetPaymentTarget.CategoryValue(split.CategoryId?.Value ?? Guid.Empty);

        private string Place(StatementRowTarget split, int year) => Targets(year).FirstOrDefault(target => target.Value == ValueOf(split)) switch
        {
            { IsLine: true } line => line.Label,
            { } category => StatementsPresentation.Unsorted(category.Label),
            _ => "a line that was removed"
        };
    }
}
