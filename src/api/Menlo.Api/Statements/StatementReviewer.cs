using Menlo.Application.Budget;
using Menlo.Application.Statements;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Statements.Entities;
using Menlo.Lib.Statements.Enums;
using Menlo.Lib.Statements.ValueObjects;
using Microsoft.EntityFrameworkCore;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Statements;

/// <summary>
/// Works out what each row of a statement is, for the member to check. A member's own choice stands. Otherwise a row is
/// the same money as a payment typed in by hand, or money moved between the household's own accounts, or what the
/// merchant's last row or payment was, or the line the agent suggests for a new merchant, or nothing yet, in that order.
/// </summary>
public sealed class StatementReviewer(IStatementContext statements, IBudgetContext budgets)
{
    /// <summary>How many days apart the two sides of the same money can be.</summary>
    public const int DaysApart = 3;

    /// <summary>
    /// Reviews a statement's rows.
    /// </summary>
    /// <param name="statement">The statement, with its rows.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    public async Task<StatementReview> ReviewAsync(Statement statement, CancellationToken cancellationToken)
    {
        List<StatementRow> open = [.. statement.Rows.Where(row => !row.IsDecided && row.Date is not null)];
        if (open.Count == 0)
        {
            return new StatementReview(statement, [.. statement.Rows.Select(row => new StatementRowReview(row, null, StatementChoiceSource.Nothing, [], true))]);
        }

        Dictionary<int, BudgetAggregate> years = [];
        foreach (int year in open.Select(row => row.Date!.Value.Year).Distinct())
        {
            if (await budgets.LoadBudgetAsync(year, cancellationToken) is { } budget)
            {
                years[year] = budget;
            }
        }

        DateOnly from = open.Min(row => row.Date!.Value).AddDays(-DaysApart);
        DateOnly to = open.Max(row => row.Date!.Value).AddDays(DaysApart);

        Matching matching = new(open, await FindTypedPaymentsAsync(statement, from, to, cancellationToken));
        ILookup<(Money, StatementDirection), DateOnly> otherAccounts = await FindOtherAccountsAsync(statement, from, to, cancellationToken);
        EarlierChoices earlier = await FindEarlierChoicesAsync(open, years, cancellationToken);

        return new StatementReview(statement, [.. statement.Rows.Select(Review)]);

        StatementRowReview Review(StatementRow row)
        {
            if (row.IsDecided || row.Date is not { } date)
            {
                return new StatementRowReview(row, null, StatementChoiceSource.Nothing, [], true);
            }

            BudgetAggregate? budget = years.GetValueOrDefault(date.Year);
            IReadOnlyList<TypedPayment> matches = matching.For(row);
            (StatementRowChoice choice, StatementChoiceSource source) = Choose();

            // A line that was removed, or stopped taking payments, since it was chosen is chosen again
            if (choice is StatementRowChoice.Payment payment && !payment.Splits.All(split => budget is not null && Takes(budget, split)))
            {
                choice = payment with { Splits = [] };
            }

            return new StatementRowReview(row, choice, source, matches, budget is not null);

            (StatementRowChoice, StatementChoiceSource) Choose()
            {
                if (row.Choice is { } chosen && (chosen is not StatementRowChoice.SameAs same || matches.Any(match => match.Id == same.PaymentId)))
                {
                    return (chosen, StatementChoiceSource.Member);
                }

                if (matching.ProposedFor(row) is { } proposed)
                {
                    return (new StatementRowChoice.SameAs(proposed.Id), StatementChoiceSource.TypedPayment);
                }

                if (matches.Count == 0 && otherAccounts[(row.Amount!.Value, Opposite(row))].Any(other => Apart(other, date) <= DaysApart))
                {
                    return (new StatementRowChoice.NotAPayment(), StatementChoiceSource.OwnAccounts);
                }

                StatementRowChoice.Payment usual = UsualPayment(statement.Layout, row);
                if (matches.Count > 0)
                {
                    // With several payments to pick from, nothing is picked for the member
                    return (usual, StatementChoiceSource.Nothing);
                }

                if (earlier.For(row, budget) is { } before)
                {
                    return (before, StatementChoiceSource.Earlier);
                }

                return row.SuggestedLineId is { } line
                       && new StatementRowTarget(line, null, row.Amount!.Value) is { } target
                       && budget is not null
                       && Takes(budget, target)
                    ? (usual with { Splits = [target] }, StatementChoiceSource.Suggested)
                    : (usual, StatementChoiceSource.Nothing);
            }
        }
    }

    /// <summary>
    /// The payment a row is when nothing else is known: its description for a note, and no line.
    /// </summary>
    /// <param name="layout">The kind of account.</param>
    /// <param name="row">The row.</param>
    public static StatementRowChoice.Payment UsualPayment(StatementLayout layout, StatementRow row) => new(UsualKind(layout, row), row.Text, []);

    // Money in on a credit card is money back. On a cheque account it is income
    internal static PaymentKind UsualKind(StatementLayout layout, StatementRow row) => (row.Direction, layout) switch
    {
        (StatementDirection.MoneyOut, _) => PaymentKind.ExpensePayment,
        (_, StatementLayout.CreditCard) => PaymentKind.Refund,
        _ => PaymentKind.IncomePayment
    };

    private static StatementDirection Opposite(StatementRow row) =>
        row.Direction == StatementDirection.MoneyIn ? StatementDirection.MoneyOut : StatementDirection.MoneyIn;

    private static int Apart(DateOnly one, DateOnly other) => Math.Abs(one.DayNumber - other.DayNumber);

    private static bool Takes(BudgetAggregate budget, StatementRowTarget split) => split switch
    {
        { LineId: { } line } => budget.Lines.Any(l => l.Id == line && l.TakesPayments),
        { CategoryId: { } category } => budget.FindCategory(category) is not null && budget.IsLowestLevel(category),
        _ => false
    };

    // The payments around the statement's days that no other row stands for
    private async Task<List<TypedPayment>> FindTypedPaymentsAsync(Statement statement, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        List<Payment> payments = await budgets.Payments
            .AsNoTracking()
            .Where(payment => payment.Date >= from && payment.Date <= to)
            .ToListAsync(cancellationToken);

        HashSet<PaymentId> linked =
        [
            .. await statements.Statements
                .Where(other => other.Id != statement.Id)
                .SelectMany(other => other.Rows)
                .Where(row => row.PaymentId != null)
                .Select(row => row.PaymentId!.Value)
                .ToListAsync(cancellationToken),
            .. statement.Rows.Where(row => row.IsDecided && row.PaymentId is not null).Select(row => row.PaymentId!.Value)
        ];

        return
        [
            .. payments
                .Where(payment => !payment.IsNothingThisMonth && !linked.Contains(payment.Id))
                .Select(payment => new TypedPayment(payment.Id, payment.Date, payment.Amount, payment.MemberId, Repeat(payment)))
        ];
    }

    private static StatementRowChoice.Payment Repeat(Payment payment) => new(
        payment.Kind,
        payment.Note,
        [.. payment.Splits.Select(split => new StatementRowTarget(split.LineId, split.CategoryId, split.Amount))]);

    // The dates of the money on the household's other accounts
    private async Task<ILookup<(Money, StatementDirection), DateOnly>> FindOtherAccountsAsync(
        Statement statement,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken)
    {
        var rows = await statements.Statements
            .Where(other => other.MemberId != statement.MemberId || other.Layout != statement.Layout)
            .SelectMany(other => other.Rows)
            .Where(row => row.Date >= from && row.Date <= to)
            .Select(row => new { row.Date, row.Amount, row.Direction })
            .ToListAsync(cancellationToken);

        return rows.ToLookup(row => (row.Amount!.Value, row.Direction!.Value), row => row.Date!.Value);
    }

    private async Task<EarlierChoices> FindEarlierChoicesAsync(
        List<StatementRow> open,
        Dictionary<int, BudgetAggregate> years,
        CancellationToken cancellationToken)
    {
        List<MerchantKey?> merchants = [.. open.Select(row => row.Merchant).Where(merchant => merchant is { IsEmpty: false }).Distinct()];
        List<StatementRow> confirmed = await statements.Statements
            .AsNoTracking()
            .SelectMany(statement => statement.Rows)
            .Where(row => merchants.Contains(row.Merchant)
                          && (row.Decision == StatementRowDecision.Payment
                              || row.Decision == StatementRowDecision.Matched
                              || row.Decision == StatementRowDecision.NotAPayment))
            .ToListAsync(cancellationToken);

        // Payments typed in by hand fill in for merchants no statement has shown yet, from the rows' years and the ones before
        int[] near = [.. years.Keys.Concat(years.Keys.Select(year => year - 1)).Distinct()];
        List<Payment> noted = await budgets.Payments
            .AsNoTracking()
            .Where(payment => payment.Note != null && near.Contains(payment.Date.Year))
            .ToListAsync(cancellationToken);

        Dictionary<LineId, LineId> copiedFrom = await budgets.Budgets
            .SelectMany(budget => budget.Lines)
            .Where(line => line.CopiedFromLineId != null)
            .Select(line => new { line.Id, CopiedFrom = line.CopiedFromLineId!.Value })
            .ToDictionaryAsync(line => line.Id, line => line.CopiedFrom, cancellationToken);

        Dictionary<CategoryId, (string Name, CategoryId? ParentId)> categories = await budgets.Budgets
            .SelectMany(budget => budget.Categories)
            .Select(category => new { category.Id, category.Name, category.ParentId })
            .ToDictionaryAsync(category => category.Id, category => (category.Name, category.ParentId), cancellationToken);

        return new EarlierChoices(confirmed, noted, copiedFrom, categories);
    }

    /// <summary>
    /// Pairs rows with the payments typed in by hand that could be the same money. A payment stands for one row only.
    /// </summary>
    private sealed class Matching
    {
        private readonly Dictionary<StatementRow, List<TypedPayment>> _matches;
        private readonly Dictionary<StatementRow, TypedPayment> _proposed = [];

        public Matching(List<StatementRow> open, List<TypedPayment> payments)
        {
            _matches = open.ToDictionary(row => row, row => payments
                .Where(payment => payment.Amount == row.Amount && row.Suits(payment.Payment.Kind) && Apart(payment.Date, row.Date!.Value) <= DaysApart)
                .OrderBy(payment => Apart(payment.Date, row.Date!.Value))
                .ThenBy(payment => payment.Date)
                .ToList());

            foreach (StatementRow row in open)
            {
                if (row.Choice is StatementRowChoice.SameAs same)
                {
                    Claim(row, same.PaymentId);
                }
            }

            // The closest pair goes first, and what it takes may leave another row with one payment, or none
            while (_matches
                .Where(pair => pair.Key.Choice is null && pair.Value.Count == 1 && !_proposed.ContainsKey(pair.Key))
                .Select(pair => (Row: pair.Key, Payment: pair.Value[0]))
                .OrderBy(pair => Apart(pair.Payment.Date, pair.Row.Date!.Value))
                .ThenBy(pair => pair.Row.Position)
                .Select(pair => ((StatementRow, TypedPayment)?)pair)
                .FirstOrDefault() is ({ } next, { } payment))
            {
                _proposed[next] = payment;
                Claim(next, payment.Id);
            }
        }

        public IReadOnlyList<TypedPayment> For(StatementRow row) => _matches[row];

        public TypedPayment? ProposedFor(StatementRow row) => _proposed.GetValueOrDefault(row);

        private void Claim(StatementRow row, PaymentId payment)
        {
            foreach ((StatementRow other, List<TypedPayment> matches) in _matches)
            {
                if (other != row)
                {
                    matches.RemoveAll(match => match.Id == payment);
                }
            }
        }
    }

    /// <summary>
    /// What was decided before about each merchant, and where that goes in another year's budget.
    /// </summary>
    private sealed class EarlierChoices(
        List<StatementRow> confirmed,
        List<Payment> noted,
        Dictionary<LineId, LineId> copiedFrom,
        Dictionary<CategoryId, (string Name, CategoryId? ParentId)> categories)
    {
        private readonly ILookup<MerchantKey, Payment> _noted = noted
            .OrderByDescending(payment => payment.Date)
            .ThenByDescending(payment => payment.CreatedAt)
            .ToLookup(payment => MerchantKey.Of(payment.Note!));

        /// <summary>What the merchant's last row was, or else its last payment. Null when nothing is known.</summary>
        public StatementRowChoice? For(StatementRow row, BudgetAggregate? budget)
        {
            if (row.Merchant is not { IsEmpty: false } merchant)
            {
                return null;
            }

            StatementRow? last = confirmed
                .Where(before => before.Merchant == merchant && before.Direction == row.Direction)
                .MaxBy(before => (before.Date, before.Position));
            if (last is { Decision: StatementRowDecision.NotAPayment })
            {
                return new StatementRowChoice.NotAPayment();
            }

            StatementRowChoice.Payment? payment = last?.Payment
                ?? (_noted[merchant].FirstOrDefault(typed => row.Suits(typed.Kind)) is { } found ? Repeat(found) : null);
            if (payment is null)
            {
                return null;
            }

            // The amounts of several splits won't fit this row, so the member splits it again
            StatementRowTarget? target = payment.Splits.Count == 1 && budget is not null ? Follow(payment.Splits[0], budget) : null;

            return new StatementRowChoice.Payment(
                payment.Kind,
                row.Text,
                target is null ? [] : [target with { Amount = row.Amount!.Value }]);
        }

        // The same place in the row's budget: the line itself, its copy, or the category of the same name
        private StatementRowTarget? Follow(StatementRowTarget target, BudgetAggregate budget)
        {
            if (target.LineId is { } line)
            {
                LineId? here = AndBefore(line)
                    .Concat(budget.Lines.Where(l => AndBefore(l.Id).Contains(line)).Select(l => l.Id))
                    .Where(id => budget.Lines.Any(l => l.Id == id))
                    .Select(id => (LineId?)id)
                    .FirstOrDefault();

                return here is { } found ? target with { LineId = found } : null;
            }

            if (target.CategoryId is not { } category || budget.FindCategory(category) is not null)
            {
                return target;
            }

            (string, string?)? name = NameOf(category);
            Category? same = name is null ? null : budget.Categories.FirstOrDefault(c => NameOf(c.Id) == name);

            return same is null ? null : target with { CategoryId = same.Id };
        }

        // A category's name and its parent's, or null once it is gone
        private (string, string?)? NameOf(CategoryId id) => categories.TryGetValue(id, out (string Name, CategoryId? ParentId) category)
            ? (category.Name, category.ParentId is { } parent && categories.TryGetValue(parent, out (string Name, CategoryId?) above) ? above.Name : null)
            : null;

        private IEnumerable<LineId> AndBefore(LineId line)
        {
            for (LineId? next = line; next is { } id; next = copiedFrom.TryGetValue(id, out LineId before) ? before : null)
            {
                yield return id;
            }
        }
    }
}
