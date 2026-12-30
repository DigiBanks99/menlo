using CSharpFunctionalExtensions;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Auth.ValueObjects;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Menlo.Lib.Statements.Entities;
using Menlo.Lib.Statements.Enums;
using Menlo.Lib.Statements.ValueObjects;

namespace Menlo.DemoHousehold;

/// <summary>
/// Turns a household's script into budgets, payments and statements. It goes through the domain month by month, as the
/// household would have, so lines are linked between years and months freeze with the plan they had.
/// </summary>
internal sealed class HouseholdBuilder
{
    public const string MemberA = "Member A";
    public const string MemberB = "Member B";

    private const int CardPaymentDay = 28;
    private const int DaysBetweenPayments = 7;

    private static readonly IReadOnlySet<BeneficiaryTagId> NoTags = new HashSet<BeneficiaryTagId>();

    private readonly HouseholdScript _script;
    private readonly DateOnly _today;
    private readonly Dictionary<Who, User> _members;
    private readonly IReadOnlySet<UserId> _memberIds;
    private readonly List<Payment> _payments = [];
    private readonly List<Statement> _statements = [];
    private readonly Dictionary<Account, decimal> _balances = new() { [Account.ChequeA] = 20_000m, [Account.ChequeB] = 10_000m };

    public HouseholdBuilder(HouseholdScript script, DateOnly today)
    {
        _script = script;
        _today = today;

        DateTimeOffset joined = At(new DateOnly(today.Year - HouseholdScript.CompleteYears, 1, 1));
        _members = new()
        {
            [Who.A] = User.Create(new ExternalUserId("demo-member-a"), "member-a@example.com", MemberA, joined).Value,
            [Who.B] = User.Create(new ExternalUserId("demo-member-b"), "member-b@example.com", MemberB, joined).Value
        };
        _memberIds = _members.Values.Select(member => member.Id).ToHashSet();
    }

    public MadeUpHousehold Build()
    {
        List<Budget> budgets = [];
        for (int yearsAgo = HouseholdScript.CompleteYears; yearsAgo >= 0; yearsAgo--)
        {
            int year = _today.Year - yearsAgo;
            Budget budget = budgets.Count == 0
                ? Budget.Create(year).Value
                : budgets[^1].CopyToNextYear(currentMonth: new DateOnly(year - 1, 12, 1)).Value;
            budgets.Add(budget);

            for (DateOnly month = new(year, 1, 1); month.Year == year && month <= _today; month = month.AddMonths(1))
            {
                Plan(budget, yearsAgo, month);
                if (month.AddMonths(1) <= _today)
                {
                    Record(budget, yearsAgo, month);
                }
            }
        }

        return new MadeUpHousehold(
            _today.Year,
            [.. _members.Values],
            budgets,
            _payments,
            _statements,
            [.. _script.Inflation.Select((percent, index) => new Dated<InflationRate>(InflationRate.Create(percent).Value, new DateOnly(budgets[index].Year, 1, 1)))],
            _script.Expected,
            _script.Quiet);
    }

    // What the household changes in its plan at the start of a month
    private void Plan(Budget budget, int yearsAgo, DateOnly month)
    {
        foreach (LineScript script in _script.Lines)
        {
            if (script.In(yearsAgo) is not { } year)
            {
                continue;
            }

            if (LineOf(budget, script) is not { } line)
            {
                if (script.Years.Length == 1 && year.Planned[month.Month - 1] == 0m)
                {
                    continue;
                }

                line = Add(budget, script, year, month);
            }

            PayFrom(budget, line, year.PaidFrom ?? script.PaidFrom, month);

            if (script.Type == LineType.Event)
            {
                PlanEvents(budget, line, year, month);
            }
            else if (Planned(line, month.Month) != year.Planned[month.Month - 1])
            {
                Must(budget.Commit(month.Month, [new LineAmount(line.Id, Rand(year.Planned[month.Month - 1]))], month));
            }
        }
    }

    private Line Add(Budget budget, LineScript script, YearScript year, DateOnly month)
    {
        Line line = budget.AddLine(
            new NewLine(
                CategoryOf(budget, script.Category).Id,
                script.Name,
                script.IsIncome ? LineDirection.Income : LineDirection.Expense,
                script.Type,
                [new Payer(MemberOf(year.PaidFrom ?? script.PaidFrom), 100)],
                Beneficiary.Household,
                script.CanBeCut),
            _memberIds,
            NoTags).Value;

        if (script.Season is { } season)
        {
            Must(budget.AddSeasonalVariation(line.Id, season.Months, percent: null, Rand(season.More), month));
        }

        return line;
    }

    private void PayFrom(Budget budget, Line line, Account account, DateOnly month)
    {
        UserId payer = MemberOf(account);
        if (line.PayersFor(month.Month, budget.TriggerMonths).Single().UserId != payer)
        {
            Must(budget.SetPayers(line.Id, month.Month, [new Payer(payer, 100)], month, _memberIds));
        }
    }

    private static void PlanEvents(Budget budget, Line line, YearScript year, DateOnly month)
    {
        for (int planned = month.Month; planned <= year.Planned.Length; planned++)
        {
            decimal amount = year.Planned[planned - 1];
            if (Planned(line, planned) == amount)
            {
                continue;
            }

            Must(budget.SetEventAmount(line.Id, planned, Rand(amount), month));
        }
    }

    // What is paid in a month, and the statements that come in after it
    private void Record(Budget budget, int yearsAgo, DateOnly month)
    {
        List<Booking> bookings = [];
        foreach (LineScript script in _script.Lines)
        {
            if (script.In(yearsAgo) is not { } year || year.Recorded[month.Month - 1] is var amount && amount == 0m)
            {
                continue;
            }

            Line line = LineOf(budget, script)!;
            for (int payment = 0; payment < script.Payments; payment++)
            {
                decimal part = decimal.Round(amount / script.Payments, 0);
                bookings.Add(new Booking(
                    year.PaidFrom ?? script.PaidFrom,
                    script.Day + (payment * DaysBetweenPayments),
                    script.Merchant,
                    payment == script.Payments - 1 ? amount - (part * payment) : part,
                    script.IsIncome ? StatementDirection.MoneyIn : StatementDirection.MoneyOut,
                    script.IsIncome ? PaymentKind.IncomePayment : PaymentKind.ExpensePayment,
                    line.Id,
                    null));
            }
        }

        Category unsorted = CategoryOf(budget, _script.Unsorted.Category);
        if (yearsAgo == 0 && _script.Unsorted.Recorded[month.Month - 1] is > 0m and var paid)
        {
            bookings.Add(new Booking(
                _script.Unsorted.PaidFrom, _script.Unsorted.Day, _script.Unsorted.Merchant, paid,
                StatementDirection.MoneyOut, PaymentKind.ExpensePayment, null, unsorted.Id));
        }

        // Paying off the card moves money between the household's own accounts, so it is no payment
        decimal onCard = bookings.Where(booking => booking.Account == Account.CardA).Sum(booking => booking.Amount);
        bookings.Add(new Booking(Account.ChequeA, CardPaymentDay, "CREDIT CARD PAYMENT", onCard, StatementDirection.MoneyOut, null, null, null));
        bookings.Add(new Booking(Account.CardA, CardPaymentDay, "PAYMENT RECEIVED THANK YOU", onCard, StatementDirection.MoneyIn, null, null, null));

        foreach (Account account in Account.All)
        {
            List<Booking> onAccount = [.. bookings.Where(booking => booking.Account == account).OrderBy(booking => booking.Day)];
            if (_script.Missing == new MissingStatement(yearsAgo, month.Month, account))
            {
                _payments.AddRange(onAccount.Where(booking => booking.Kind is not null).Select(booking => Pay(budget, month, booking)));
                onAccount.ForEach(booking => BalanceAfter(booking));
            }
            else
            {
                Import(budget, month, account, onAccount);
            }
        }
    }

    private void Import(Budget budget, DateOnly month, Account account, List<Booking> bookings)
    {
        Statement statement = Statement.Import(
            MemberOf(account),
            account.Layout,
            StatementPeriod.Create(month, month.AddMonths(1).AddDays(-1)).Value,
            [.. bookings.Select(booking => new ReadStatementRow.Read(new MonthAndDay(month.Month, booking.Day), booking.Merchant, Rand(booking.Amount), booking.Direction, BalanceAfter(booking)))],
            MemberOf(account),
            At(month.AddMonths(1))).Value;

        foreach ((int index, Booking booking) in bookings.Index())
        {
            if (booking.Kind is not { } kind)
            {
                Must(statement.ConfirmNotAPayment(index + 1));
                continue;
            }

            Payment payment = Pay(budget, month, booking);
            _payments.Add(payment);
            Must(statement.ConfirmPayment(
                index + 1,
                new StatementRowChoice.Payment(kind, booking.Merchant, [new StatementRowTarget(booking.LineId, booking.CategoryId, Rand(booking.Amount))]),
                payment.Id));
        }

        // Every row is decided, so there is nothing to ask the model about
        statement.FinishSuggesting();
        _statements.Add(statement);
    }

    private Payment Pay(Budget budget, DateOnly month, Booking booking) => Payment.Record(
        budget,
        new NewPayment(
            booking.Kind,
            new DateOnly(month.Year, month.Month, booking.Day),
            Rand(booking.Amount),
            MemberOf(booking.Account),
            booking.Merchant,
            [new NewPaymentSplit(booking.LineId, booking.CategoryId, Rand(booking.Amount))])).Value;

    private Money? BalanceAfter(Booking booking)
    {
        if (booking.Account.Layout == StatementLayout.CreditCard)
        {
            return null;
        }

        _balances[booking.Account] += booking.Direction == StatementDirection.MoneyIn ? booking.Amount : -booking.Amount;
        return Rand(_balances[booking.Account]);
    }

    private static Line? LineOf(Budget budget, LineScript script) => budget.Lines.FirstOrDefault(line => line.Name == script.Name);

    private static Category CategoryOf(Budget budget, string name) =>
        budget.Categories.FirstOrDefault(category => category.Name == name) ?? budget.AddCategory(name, parentId: null).Value;

    private static decimal Planned(Line line, int month) =>
        line.PlannedAmounts.FirstOrDefault(planned => planned.Month == month)?.Amount.Amount ?? 0m;

    private UserId MemberOf(Account account) => _members[account.Owner].Id;

    private static Money Rand(decimal amount) => Money.Create(amount, Payment.Currency).Value;

    private static DateTimeOffset At(DateOnly day) => new(day, new TimeOnly(8, 0), TimeSpan.Zero);

    private static void Must<T, TError>(Result<T, TError> result) => _ = result.Value;

    private static void Must<TError>(UnitResult<TError> result)
    {
        if (result.IsFailure)
        {
            throw new InvalidOperationException($"The domain refused a step of the made-up household: {result.Error}");
        }
    }

    // A row on a statement, or a payment typed in while the statement is missing. Without a kind it is no payment
    private sealed record Booking(
        Account Account,
        int Day,
        string Merchant,
        decimal Amount,
        StatementDirection Direction,
        PaymentKind? Kind,
        LineId? LineId,
        CategoryId? CategoryId);
}
