using Menlo.Application.Auth;
using Menlo.Application.Budget;
using Menlo.Application.Tests.Fixtures;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Auth.ValueObjects;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Application.Tests.Budget;

/// <summary>
/// The home loan is saved with its budget, loads with it and goes with it.
/// </summary>
[ClassDataSource<PersistenceFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel("Persistence")]
public sealed class HomeLoanIntegrationTests(PersistenceFixture fixture)
{
    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task AHomeLoanWithNewLinesIsSaved()
    {
        User wilma = await SaveUserAsync();
        BudgetAggregate budget = BudgetAggregate.Create(fixture.TakeYears()).Value;
        DateOnly january = new(budget.Year, 1, 1);
        HomeLoan loan = budget.SetUpHomeLoan(Setup(budget.Year, wilma) with { MonthlyFee = new NewHomeLoanLine(Rand(69)) }, Members(wilma), january).Value;

        await SaveAsync(budget);
        BudgetAggregate stored = (await LoadAsync(budget.Year)).ShouldNotBeNull();

        ItShouldKeepTheLoan();
        ItShouldKeepItsRates();
        ItShouldKeepWhatItsLinesPlan();
        ItShouldWorkOutTheSameMonths();

        void ItShouldKeepTheLoan() => stored.HomeLoan.ShouldNotBeNull().ShouldSatisfyAllConditions(
            l => l.Id.ShouldBe(loan.Id),
            l => l.BudgetId.ShouldBe(budget.Id),
            l => l.Owed.ShouldBe(Rand(1_000_000)),
            l => l.OwedAtEndOf.ShouldBe(new DateOnly(budget.Year - 1, 12, 1)),
            l => l.MonthsLeft.ShouldBe(240),
            l => l.InterestLineId.ShouldBe(loan.InterestLineId),
            l => l.CapitalLineId.ShouldBe(loan.CapitalLineId),
            l => l.MonthlyFeeLineId.ShouldBe(loan.MonthlyFeeLineId),
            l => l.ExtraPaymentsLineId.ShouldBeNull(),
            l => l.CreatedBy.ShouldBe(TestAuditStampFactory.TestUserId),
            l => l.CreatedAt.ShouldNotBeNull());

        void ItShouldKeepItsRates() => stored.HomeLoan!.Rates.Select(r => (r.CountsFrom, r.Percent))
            .ShouldBe([(january, 10.5m), (new DateOnly(budget.Year, 6, 15), 10.25m)]);

        void ItShouldKeepWhatItsLinesPlan() => Planned(stored, loan.InterestLineId).ShouldBe(Planned(budget, loan.InterestLineId));

        void ItShouldWorkOutTheSameMonths() => stored.HomeLoanMonths(january).ShouldBe(budget.HomeLoanMonths(january));
    }

    [Test]
    public async Task AHomeLoanIsSetUpWithLinesThatHavePayments()
    {
        User wilma = await SaveUserAsync();
        int year = fixture.TakeYears();
        DateOnly march = new(year, 3, 1);
        BudgetAggregate budget = BudgetAggregate.Create(year).Value;
        Category bank = budget.AddCategory("Bank", parentId: null).Value;
        Line bond = budget.AddLine(
            new NewLine(bank.Id, "Bond", LineDirection.Expense, LineType.Fixed, [new Payer(wilma.Id, 100)], Beneficiary.Household),
            Members(wilma),
            new HashSet<BeneficiaryTagId>()).Value;
        budget.Commit(1, [new LineAmount(bond.Id, Rand(9_900))], new DateOnly(year, 1, 1)).IsSuccess.ShouldBeTrue();
        await SaveAsync(budget);
        Payment payment = Payment.Record(budget, new NewPayment(
            PaymentKind.ExpensePayment,
            new DateOnly(year, 1, 25),
            Rand(9_900),
            wilma.Id,
            null,
            [new NewPaymentSplit(bond.Id, null, Rand(9_900))])).Value;
        await InContextAsync(context =>
        {
            context.Payments.Add(payment);
            return Task.CompletedTask;
        });

        await ChangeAsync(year, b => b.SetUpHomeLoan(
            Setup(year, wilma) with { OwedAtEndOf = new DateOnly(year, 2, 1), Interest = new ExistingHomeLoanLine(bond.Id) }, Members(wilma), march).IsSuccess.ShouldBeTrue());
        BudgetAggregate stored = (await LoadAsync(year)).ShouldNotBeNull();

        ItShouldKeepTheLineAsItWas();
        ItShouldPlanTheInterestFromTheCurrentMonth();
        await ItShouldKeepThePayment();

        void ItShouldKeepTheLineAsItWas() => stored.Lines.Single(l => l.Id == bond.Id).ShouldSatisfyAllConditions(
            l => l.CategoryId.ShouldBe(bank.Id),
            l => l.Payers.ShouldHaveSingleItem().UserId.ShouldBe(wilma.Id),
            l => l.PlannedAmounts.Where(p => p.Month < 3).ShouldAllBe(p => p.Amount.Amount == 9_900m));

        void ItShouldPlanTheInterestFromTheCurrentMonth() =>
            Planned(stored, bond.Id).Single(p => p.Month == 3).Amount.ShouldBe(stored.HomeLoanMonths(march)[0].Interest.Amount);

        async Task ItShouldKeepThePayment() => await InContextAsync(async context =>
            (await context.Payments.AsNoTracking().SingleAsync(p => p.Id == payment.Id, Cancellation)).Splits.ShouldHaveSingleItem().LineId.ShouldBe(bond.Id));
    }

    [Test]
    public async Task ASavedHomeLoanIsRemovedAndSetUpAgain()
    {
        User wilma = await SaveUserAsync();
        (int year, HomeLoan loan) = await SavedLoanAsync(wilma);
        DateOnly january = new(year, 1, 1);

        await ChangeAsync(year, b => b.RemoveHomeLoan(january).IsSuccess.ShouldBeTrue());
        BudgetAggregate without = (await LoadAsync(year)).ShouldNotBeNull();
        await ChangeAsync(year, b => b.SetUpHomeLoan(
            Setup(year, wilma) with { Interest = new ExistingHomeLoanLine(loan.InterestLineId), Capital = new ExistingHomeLoanLine(loan.CapitalLineId) },
            Members(wilma),
            january).IsSuccess.ShouldBeTrue());
        BudgetAggregate again = (await LoadAsync(year)).ShouldNotBeNull();

        without.HomeLoan.ShouldBeNull();
        without.Lines.Select(l => l.Id).ShouldBe([loan.InterestLineId, loan.CapitalLineId], ignoreOrder: true);
        again.HomeLoan.ShouldNotBeNull().Id.ShouldNotBe(loan.Id);
        Planned(again, loan.InterestLineId).ShouldBe(Planned(without, loan.InterestLineId));
    }

    [Test]
    public async Task TwoRequestsSetUpAHomeLoanAtOnce()
    {
        User wilma = await SaveUserAsync();
        int year = fixture.TakeYears();
        DateOnly january = new(year, 1, 1);
        await SaveAsync(BudgetAggregate.Create(year).Value);
        using IServiceScope first = fixture.Services.CreateScope();
        using IServiceScope second = fixture.Services.CreateScope();
        IBudgetContext firstContext = first.ServiceProvider.GetRequiredService<IBudgetContext>();
        IBudgetContext secondContext = second.ServiceProvider.GetRequiredService<IBudgetContext>();
        (await firstContext.LoadBudgetAsync(year, Cancellation))!.SetUpHomeLoan(Setup(year, wilma), Members(wilma), january).IsSuccess.ShouldBeTrue();
        (await secondContext.LoadBudgetAsync(year, Cancellation))!.SetUpHomeLoan(Setup(year, wilma), Members(wilma), january).IsSuccess.ShouldBeTrue();

        await firstContext.SaveChangesAsync(Cancellation);
        Exception refused = await Should.ThrowAsync<DbUpdateException>(() => secondContext.SaveChangesAsync(Cancellation));

        BudgetConflicts.IsConflict(refused).ShouldBeTrue();
        (await LoadAsync(year))!.Lines.Count.ShouldBe(2);
    }

    [Test]
    public async Task ABudgetIsDeletedWithItsHomeLoan()
    {
        (int year, HomeLoan loan) = await SavedLoanAsync(await SaveUserAsync());

        await InContextAsync(async context =>
        {
            BudgetAggregate budget = (await context.LoadBudgetAsync(year, Cancellation))!;
            foreach (Line line in budget.Lines)
            {
                context.Entry(line).State = EntityState.Deleted;
            }

            context.Budgets.Remove(budget);
        });

        (await LoadAsync(year)).ShouldBeNull();
        await InContextAsync(async context => (await context.Database
            .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM budget.home_loan_rates WHERE home_loan_id = {loan.Id.Value}")
            .SingleAsync(Cancellation)).ShouldBe(0));
    }

    [Test]
    public async Task ACopiedLoanIsStartedAgainWithTheChangeToTheYearBeforeIt()
    {
        User wilma = await SaveUserAsync();
        BudgetAggregate budget = BudgetAggregate.Create(fixture.TakeYears(2)).Value;
        DateOnly january = new(budget.Year, 1, 1);
        HomeLoan loan = budget.SetUpHomeLoan(Setup(budget.Year, wilma), Members(wilma), january).Value;
        BudgetAggregate next = budget.CopyToNextYear(currentMonth: january).Value;
        await SaveAsync(budget);
        await SaveAsync(next);

        BudgetAggregate copied = (await LoadAsync(next.Year)).ShouldNotBeNull();
        await InContextAsync(async context =>
        {
            BudgetAggregate first = (await context.LoadBudgetAsync(budget.Year, Cancellation))!;
            BudgetAggregate second = (await context.LoadBudgetAsync(next.Year, Cancellation))!;
            first.Override(loan.CapitalLineId, 12, Rand(5_000_000), january);
            first.CarryHomeLoanTo(second, january, [Rate(new DateOnly(budget.Year, 6, 15), 9m), Rate(new DateOnly(next.Year, 3, 1), 8m)]).ShouldBeTrue();
        });
        BudgetAggregate stored = (await LoadAsync(next.Year)).ShouldNotBeNull();

        copied.HomeLoan.ShouldNotBeNull().ShouldSatisfyAllConditions(
            l => l.IsCarriedOver.ShouldBeTrue(),
            l => l.MonthsLeft.ShouldBe(228),
            l => l.Rates.ShouldHaveSingleItem().Percent.ShouldBe(10.25m));
        stored.HomeLoan.ShouldNotBeNull().ShouldSatisfyAllConditions(
            l => l.Id.ShouldBe(copied.HomeLoan!.Id),
            l => l.Owed.ShouldBe(Rand(0)),
            l => l.Rates.Select(r => (r.CountsFrom, r.Percent)).ShouldBe([(new DateOnly(budget.Year, 6, 15), 9m), (new DateOnly(next.Year, 3, 1), 8m)]));
        Planned(stored, stored.HomeLoan!.InterestLineId).ShouldAllBe(month => month.Amount == 0m);
    }

    [Test]
    public async Task AWithdrawalIsSavedWithTheLoanAndRemoved()
    {
        (int year, HomeLoan _) = await SavedLoanAsync(await SaveUserAsync());
        DateOnly today = new(year, 2, 20);

        await ChangeAsync(year, b => b.AddHomeLoanWithdrawal(new DateOnly(year, 2, 10), Rand(20_000.55m), today).IsSuccess.ShouldBeTrue());
        HomeLoanWithdrawal stored = (await LoadAsync(year)).ShouldNotBeNull().HomeLoan!.Withdrawals.ShouldHaveSingleItem();
        await ChangeAsync(year, b => b.RemoveHomeLoanWithdrawal(stored.Id, new DateOnly(year, 2, 1)).IsSuccess.ShouldBeTrue());

        stored.Date.ShouldBe(new DateOnly(year, 2, 10));
        stored.Amount.ShouldBe(Rand(20_000.55m));
        (await LoadAsync(year))!.HomeLoan!.Withdrawals.ShouldBeEmpty();
    }

    private async Task<(int Year, HomeLoan Loan)> SavedLoanAsync(User payer)
    {
        BudgetAggregate budget = BudgetAggregate.Create(fixture.TakeYears()).Value;
        HomeLoan loan = budget.SetUpHomeLoan(Setup(budget.Year, payer), Members(payer), new DateOnly(budget.Year, 1, 1)).Value;
        await SaveAsync(budget);
        return (budget.Year, loan);
    }

    // R1 000 000 owed at the end of last December, with 240 months left
    private static HomeLoanSetup Setup(int year, User payer) => new(
        Rand(1_000_000),
        new DateOnly(year - 1, 12, 31),
        240,
        [Rate(new DateOnly(year, 1, 1), 10.5m), Rate(new DateOnly(year, 6, 15), 10.25m)],
        new NewHomeLoanLine(),
        new NewHomeLoanLine(),
        null,
        null,
        null,
        null,
        [new Payer(payer.Id, 100)]);

    private static Dated<InterestRate> Rate(DateOnly countsFrom, decimal percent) => new(InterestRate.Create(percent).Value, countsFrom);

    private static HashSet<UserId> Members(User user) => [user.Id];

    private static List<(int Month, decimal Amount)> Planned(BudgetAggregate budget, LineId lineId) =>
        [.. budget.Lines.Single(l => l.Id == lineId).PlannedAmounts.OrderBy(p => p.Month).Select(p => (p.Month, p.Amount.Amount))];

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private Task SaveAsync(BudgetAggregate budget) => InContextAsync(context =>
    {
        context.Budgets.Add(budget);
        return Task.CompletedTask;
    });

    private Task ChangeAsync(int year, Action<BudgetAggregate> change) =>
        InContextAsync(async context => change((await context.LoadBudgetAsync(year, Cancellation))!));

    private async Task InContextAsync(Func<IBudgetContext, Task> work)
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        await work(context);
        await context.SaveChangesAsync(Cancellation);
    }

    private async Task<BudgetAggregate?> LoadAsync(int year)
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        return await context.Budgets.AsNoTracking().SingleOrDefaultAsync(b => b.Year == year, Cancellation);
    }

    private async Task<User> SaveUserAsync()
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        IUserContext context = scope.ServiceProvider.GetRequiredService<IUserContext>();
        User user = User.Create(
                new ExternalUserId($"external-{Guid.NewGuid():N}"),
                $"test-{Guid.NewGuid():N}@menlo.app",
                "Home Loan Test Member",
                TestClock.Start)
            .Value;
        context.Users.Add(user);
        await context.SaveChangesAsync(Cancellation);
        return user;
    }
}
