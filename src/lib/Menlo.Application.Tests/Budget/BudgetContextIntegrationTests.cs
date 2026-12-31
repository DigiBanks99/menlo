using Menlo.Application.Auth;
using Menlo.Application.Budget;
using Menlo.Application.Budget.EntityConfigurations;
using Menlo.Application.Common;
using Menlo.Application.Tests.Fixtures;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Auth.ValueObjects;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Application.Tests.Budget;

[ClassDataSource<PersistenceFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel("Persistence")]
public sealed class BudgetContextIntegrationTests(PersistenceFixture fixture)
{
    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task ABudgetIsSaved()
    {
        BudgetAggregate budget = BudgetAggregate.Create(fixture.TakeYears()).Value;

        await SaveAsync(budget);
        BudgetAggregate? stored = await LoadAsync(budget.Year);

        ItShouldBeStoredUnderItsYear();
        ItShouldBeStampedByWhoeverSavedIt();

        void ItShouldBeStoredUnderItsYear() => stored.ShouldNotBeNull().ShouldSatisfyAllConditions(
            b => b.Id.ShouldBe(budget.Id),
            b => b.Year.ShouldBe(budget.Year));

        void ItShouldBeStampedByWhoeverSavedIt() => stored!.ShouldSatisfyAllConditions(
            b => b.CreatedBy.ShouldBe(TestAuditStampFactory.TestUserId),
            b => b.CreatedAt.ShouldNotBeNull(),
            b => b.ModifiedBy.ShouldBe(TestAuditStampFactory.TestUserId),
            b => b.ModifiedAt.ShouldNotBeNull());
    }

    [Test]
    public async Task ASecondBudgetIsSavedForTheSameYear()
    {
        int year = fixture.TakeYears();
        await SaveAsync(BudgetAggregate.Create(year).Value);

        Exception? exception = await CatchAsync(() => SaveAsync(BudgetAggregate.Create(year).Value));

        ItShouldBeRefusedByTheYearIndex();

        void ItShouldBeRefusedByTheYearIndex() => exception
            .ShouldBeOfType<DbUpdateException>()
            .InnerException.ShouldBeOfType<PostgresException>().ShouldSatisfyAllConditions(
                e => e.SqlState.ShouldBe(PostgresErrorCodes.UniqueViolation),
                e => e.ConstraintName.ShouldBe(BudgetEntityTypeConfiguration.YearIndexName));
    }

    [Test]
    public async Task ABudgetIsSavedWithItsCategories()
    {
        BudgetAggregate budget = BudgetAggregate.Create(fixture.TakeYears()).Value;
        Category home = budget.AddCategory("Home", parentId: null).Value;
        Category electricity = budget.AddCategory("Electricity", home.Id).Value;

        await SaveAsync(budget);
        BudgetAggregate? stored = await LoadAsync(budget.Year);

        ItShouldLoadTheCategoriesWithTheBudget();
        ItShouldKeepTheTree();
        ItShouldStampEachCategory();

        void ItShouldLoadTheCategoriesWithTheBudget() => stored.ShouldNotBeNull().Categories
            .Select(c => c.Id).ShouldBe([home.Id, electricity.Id], ignoreOrder: true);

        void ItShouldKeepTheTree() => stored!.Categories.Single(c => c.Id == electricity.Id).ShouldSatisfyAllConditions(
            c => c.Name.ShouldBe("Electricity"),
            c => c.ParentId.ShouldBe(home.Id),
            c => c.BudgetId.ShouldBe(budget.Id));

        void ItShouldStampEachCategory() => stored!.Categories.ShouldAllBe(c =>
            c.CreatedBy == TestAuditStampFactory.TestUserId && c.CreatedAt != null);
    }

    [Test]
    public async Task ACategoryIsAddedToASavedBudget()
    {
        BudgetAggregate budget = BudgetAggregate.Create(fixture.TakeYears()).Value;
        Category home = budget.AddCategory("Home", parentId: null).Value;
        await SaveAsync(budget);

        Category school = await ChangeAsync(budget.Year, b => b.AddCategory("School", parentId: null).Value);
        Category electricity = await ChangeAsync(budget.Year, b => b.AddCategory("Electricity", home.Id).Value);
        BudgetAggregate? stored = await LoadAsync(budget.Year);

        ItShouldStoreTheNewCategories();

        void ItShouldStoreTheNewCategories() => stored.ShouldNotBeNull().Categories
            .Select(c => (c.Id, c.Name, c.ParentId))
            .ShouldBe([(home.Id, "Home", null), (school.Id, "School", null), (electricity.Id, "Electricity", home.Id)], ignoreOrder: true);
    }

    [Test]
    public async Task ASuggestionAndWhatWasDismissedKeepTheirBandsAsTheirNames()
    {
        User wilma = await SaveUserAsync();
        BudgetAggregate budget = BudgetAggregate.Create(fixture.TakeYears()).Value;
        Category water = budget.AddCategory("Water", parentId: null).Value;
        Line line = budget.AddLine(
            new NewLine(water.Id, "Municipal water", LineDirection.Expense, LineType.Variable, [new Payer(wilma.Id, 100)], Beneficiary.ForMember(wilma.Id), CanBeCut: true),
            new HashSet<UserId> { wilma.Id },
            new HashSet<BeneficiaryTagId>()).Value;
        SuggestionTrigger[] triggers = [SuggestionTrigger.VariableOverTrend, SuggestionTrigger.VariableUnderTrend, SuggestionTrigger.ProvisionOver, SuggestionTrigger.FixedAmountChanged, SuggestionTrigger.EventMissed];
        List<(SuggestionTrigger Trigger, VarianceBand Band)> made = [.. triggers.Zip(VarianceBand.All)];
        foreach ((SuggestionTrigger trigger, VarianceBand band) in made)
        {
            budget.Suggest(line.Id, trigger, band, $"Suggest {band}", $"Reason {band}").IsSuccess.ShouldBeTrue();
        }

        budget.Proposals.Where(p => p.Band == VarianceBand.Better).ShouldHaveSingleItem();
        budget.DismissProposal(budget.Proposals.Single(p => p.Band == VarianceBand.WellWorse).Id).IsSuccess.ShouldBeTrue();
        budget.DismissProposal(budget.Proposals.Single(p => p.Band == VarianceBand.NotKnown).Id).IsSuccess.ShouldBeTrue();
        Proposal memberProposal = budget.CreateProposal("Holiday").Value;

        await SaveAsync(budget);
        BudgetAggregate? stored = await LoadAsync(budget.Year);

        ItShouldReadEverySuggestionsBandBack();
        ItShouldLeaveAMembersProposalWithoutABand();
        ItShouldReadWhatWasDismissedBack();
        await ItShouldStoreTheSameNamesAsBefore();

        void ItShouldReadEverySuggestionsBandBack() => stored!.Proposals.Where(p => p.IsSuggestion)
            .Select(p => (p.Trigger!.Value, p.Band))
            .ShouldBe(made.Where(m => m.Band != VarianceBand.WellWorse && m.Band != VarianceBand.NotKnown).Select(m => (m.Trigger, (VarianceBand?)m.Band)), ignoreOrder: true);

        void ItShouldLeaveAMembersProposalWithoutABand() =>
            stored!.Proposals.Single(p => p.Id == memberProposal.Id).Band.ShouldBeNull();

        void ItShouldReadWhatWasDismissedBack() => stored!.DismissedSuggestions
            .Select(d => (d.Trigger, d.Band))
            .ShouldBe(made.Where(m => m.Band == VarianceBand.WellWorse || m.Band == VarianceBand.NotKnown), ignoreOrder: true);

        async Task ItShouldStoreTheSameNamesAsBefore()
        {
            using IServiceScope scope = fixture.Services.CreateScope();
            DbContext context = (DbContext)scope.ServiceProvider.GetRequiredService<IBudgetContext>();
            Guid id = budget.Id.Value;
            List<string> proposals = await context.Database
                .SqlQuery<string>($"SELECT band AS \"Value\" FROM budget.proposals WHERE budget_id = {id} AND band IS NOT NULL")
                .ToListAsync(Cancellation);
            List<string> dismissed = await context.Database
                .SqlQuery<string>($"SELECT band AS \"Value\" FROM budget.dismissed_suggestions WHERE budget_id = {id}")
                .ToListAsync(Cancellation);

            proposals.ShouldBe(["OnPlan", "Better", "Worse"], ignoreOrder: true);
            dismissed.ShouldBe(["NotKnown", "WellWorse"], ignoreOrder: true);
        }
    }

    [Test]
    public async Task ASuggestionAndWhatWasDismissedKeepTheNetTheyWereFor()
    {
        User wilma = await SaveUserAsync();
        BudgetAggregate budget = BudgetAggregate.Create(fixture.TakeYears()).Value;
        Category water = budget.AddCategory("Water", parentId: null).Value;
        Line line = budget.AddLine(
            new NewLine(water.Id, "Municipal water", LineDirection.Expense, LineType.Variable, [new Payer(wilma.Id, 100)], Beneficiary.ForMember(wilma.Id), CanBeCut: true),
            new HashSet<UserId> { wilma.Id },
            new HashSet<BeneficiaryTagId>()).Value;
        NetFigure member = new(wilma.Id, Money.Create(-250.50m, "ZAR").Value);
        NetFigure household = new(null, Money.Create(-1000m, "ZAR").Value);
        budget.Suggest(line.Id, SuggestionTrigger.NetCut, VarianceBand.OnPlan, "Cut", "Reason", member).IsSuccess.ShouldBeTrue();
        budget.Suggest(line.Id, SuggestionTrigger.NetPause, VarianceBand.OnPlan, "Pause", "Reason", household).IsSuccess.ShouldBeTrue();
        budget.Suggest(line.Id, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse, "Plan", "Reason").IsSuccess.ShouldBeTrue();
        budget.DismissProposal(budget.Proposals.Single(p => p.Trigger == SuggestionTrigger.NetPause).Id).IsSuccess.ShouldBeTrue();
        budget.DismissProposal(budget.Proposals.Single(p => p.Trigger == SuggestionTrigger.VariableOverTrend).Id).IsSuccess.ShouldBeTrue();

        await SaveAsync(budget);
        BudgetAggregate? stored = await LoadAsync(budget.Year);

        stored!.Proposals.ShouldHaveSingleItem().Net.ShouldBe(member);
        stored.DismissedSuggestions.Single(d => d.Trigger == SuggestionTrigger.NetPause).Net.ShouldBe(household);
        stored.DismissedSuggestions.Single(d => d.Trigger == SuggestionTrigger.VariableOverTrend).Net.ShouldBeNull();
    }

    [Test]
    public async Task ALineIsSavedWithItsPayersAndBeneficiary()
    {
        User wilma = await SaveUserAsync();
        User pieter = await SaveUserAsync();
        BeneficiaryTag tag = await SaveTagAsync($"Child A {Guid.NewGuid():N}");
        BudgetAggregate budget = BudgetAggregate.Create(fixture.TakeYears()).Value;
        Category water = budget.AddCategory("Water", parentId: null).Value;
        Line line = budget.AddLine(
            new NewLine(
                water.Id,
                "Municipal water",
                LineDirection.Expense,
                LineType.Provision,
                [new Payer(wilma.Id, 70), new Payer(pieter.Id, 30)],
                Beneficiary.ForTag(tag.Id),
                CanBeCut: true),
            new HashSet<UserId> { wilma.Id, pieter.Id },
            new HashSet<BeneficiaryTagId> { tag.Id }).Value;

        await SaveAsync(budget);
        BudgetAggregate? stored = await LoadAsync(budget.Year);

        ItShouldLoadTheLineWithTheBudget();
        ItShouldKeepWhatWasGiven();
        ItShouldKeepThePayers();
        ItShouldStampTheLine();

        void ItShouldLoadTheLineWithTheBudget() => stored.ShouldNotBeNull().Lines
            .ShouldHaveSingleItem().Id.ShouldBe(line.Id);

        void ItShouldKeepWhatWasGiven() => stored!.Lines.Single().ShouldSatisfyAllConditions(
            l => l.BudgetId.ShouldBe(budget.Id),
            l => l.CategoryId.ShouldBe(water.Id),
            l => l.Name.ShouldBe("Municipal water"),
            l => l.Direction.ShouldBe(LineDirection.Expense),
            l => l.LineType.ShouldBe(LineType.Provision),
            l => l.CanBeCut.ShouldBeTrue(),
            l => l.Beneficiary.ShouldBe(Beneficiary.ForTag(tag.Id)));

        void ItShouldKeepThePayers() => stored!.Lines.Single().Payers
            .ShouldBe([new Payer(wilma.Id, 70), new Payer(pieter.Id, 30)], ignoreOrder: true);

        void ItShouldStampTheLine() => stored!.Lines.Single().ShouldSatisfyAllConditions(
            l => l.CreatedBy.ShouldBe(TestAuditStampFactory.TestUserId),
            l => l.CreatedAt.ShouldNotBeNull());
    }

    [Test]
    public async Task ALineForTheHouseholdAndALineForAMemberAreSaved()
    {
        User wilma = await SaveUserAsync();
        BudgetAggregate budget = BudgetAggregate.Create(fixture.TakeYears()).Value;
        Category home = budget.AddCategory("Home", parentId: null).Value;
        NewLine Draft(Beneficiary beneficiary) => new(
            home.Id, "Levy", LineDirection.Expense, LineType.Fixed, [new Payer(wilma.Id, 100)], beneficiary);
        HashSet<UserId> members = [wilma.Id];
        budget.AddLine(Draft(Beneficiary.Household), members, new HashSet<BeneficiaryTagId>());
        budget.AddLine(Draft(Beneficiary.ForMember(wilma.Id)), members, new HashSet<BeneficiaryTagId>());

        await SaveAsync(budget);
        BudgetAggregate? stored = await LoadAsync(budget.Year);

        ItShouldKeepEachBeneficiary();

        void ItShouldKeepEachBeneficiary() => stored.ShouldNotBeNull().Lines
            .Select(l => l.Beneficiary)
            .ShouldBe([Beneficiary.Household, Beneficiary.ForMember(wilma.Id)], ignoreOrder: true);
    }

    [Test]
    public async Task ALineIsSavedWithAPayerWhoIsNotAUser()
    {
        BudgetAggregate budget = BudgetAggregate.Create(fixture.TakeYears()).Value;
        Category home = budget.AddCategory("Home", parentId: null).Value;
        UserId stranger = UserId.NewId();
        budget.AddLine(
            new NewLine(home.Id, "Levy", LineDirection.Expense, LineType.Fixed, [new Payer(stranger, 100)], Beneficiary.Household),
            new HashSet<UserId> { stranger },
            new HashSet<BeneficiaryTagId>());

        Exception? exception = await CatchAsync(() => SaveAsync(budget));

        ItShouldBeRefusedByTheDatabase();

        void ItShouldBeRefusedByTheDatabase() => exception
            .ShouldBeOfType<DbUpdateException>()
            .InnerException.ShouldBeOfType<PostgresException>()
            .SqlState.ShouldBe(PostgresErrorCodes.ForeignKeyViolation);
    }

    [Test]
    public async Task ATagIsSavedAndRenamed()
    {
        BeneficiaryTag tag = await SaveTagAsync($"Child A {Guid.NewGuid():N}");

        using (IServiceScope scope = fixture.Services.CreateScope())
        {
            IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
            BeneficiaryTag stored = await context.BeneficiaryTags.SingleAsync(t => t.Id == tag.Id, Cancellation);
            stored.Rename("Sam");
            await context.SaveChangesAsync(Cancellation);
        }

        using IServiceScope readScope = fixture.Services.CreateScope();
        BeneficiaryTag renamed = await readScope.ServiceProvider.GetRequiredService<IBudgetContext>()
            .BeneficiaryTags.AsNoTracking().SingleAsync(t => t.Id == tag.Id, Cancellation);

        ItShouldTakeTheNewName();
        ItShouldStampTheChange();

        void ItShouldTakeTheNewName() => renamed.Name.ShouldBe("Sam");

        void ItShouldStampTheChange() => renamed.ShouldSatisfyAllConditions(
            t => t.CreatedBy.ShouldBe(TestAuditStampFactory.TestUserId),
            t => t.ModifiedAt.ShouldNotBeNull());
    }

    [Test]
    public async Task ALineThatTakesNoPaymentsIsSavedAsSuch()
    {
        User wilma = await SaveUserAsync();
        BudgetAggregate budget = BudgetAggregate.Create(fixture.TakeYears()).Value;
        Category pay = budget.AddCategory("Pay", parentId: null).Value;
        Line payslip = budget.AddLine(
            new NewLine(pay.Id, "Payslip", LineDirection.Income, LineType.Fixed, [new Payer(wilma.Id, 100)], Beneficiary.Household, TakesPayments: false),
            new HashSet<UserId> { wilma.Id },
            new HashSet<BeneficiaryTagId>()).Value;
        Line salary = budget.AddLine(
            new NewLine(pay.Id, "Salary", LineDirection.Income, LineType.Fixed, [new Payer(wilma.Id, 100)], Beneficiary.Household),
            new HashSet<UserId> { wilma.Id },
            new HashSet<BeneficiaryTagId>()).Value;

        await SaveAsync(budget);
        BudgetAggregate? stored = await LoadAsync(budget.Year);

        ItShouldKeepWhetherEachLineTakesPayments();

        void ItShouldKeepWhetherEachLineTakesPayments() => stored.ShouldNotBeNull().Lines
            .Select(l => (l.Id, l.TakesPayments))
            .ShouldBe([(payslip.Id, false), (salary.Id, true)], ignoreOrder: true);
    }

    [Test]
    public async Task APaymentIsSavedWithItsSplits()
    {
        (BudgetAggregate budget, Line water, Category transport, User wilma) = await SaveBudgetWithALineAsync();
        Payment payment = Payment.Record(budget, new NewPayment(
            PaymentKind.Refund,
            new DateOnly(budget.Year, 3, 14),
            Money.Create(1000.50m, "ZAR").Value,
            wilma.Id,
            "Municipality",
            [
                new NewPaymentSplit(water.Id, null, Money.Create(600.25m, "ZAR").Value),
                new NewPaymentSplit(null, transport.Id, Money.Create(400.25m, "ZAR").Value)
            ])).Value;

        await SavePaymentAsync(payment);
        Payment? stored = await LoadPaymentAsync(payment.Id);

        ItShouldKeepWhatWasGiven();
        ItShouldLoadTheSplitsWithThePayment();
        ItShouldStampThePayment();

        void ItShouldKeepWhatWasGiven() => stored.ShouldNotBeNull().ShouldSatisfyAllConditions(
            p => p.BudgetId.ShouldBe(budget.Id),
            p => p.Kind.ShouldBe(PaymentKind.Refund),
            p => p.Date.ShouldBe(new DateOnly(budget.Year, 3, 14)),
            p => p.Amount.ShouldBe(Money.Create(1000.50m, "ZAR").Value),
            p => p.MemberId.ShouldBe(wilma.Id),
            p => p.Note.ShouldBe("Municipality"),
            p => p.IsNothingThisMonth.ShouldBeFalse());

        void ItShouldLoadTheSplitsWithThePayment() => stored!.Splits
            .Select(s => (s.LineId, s.CategoryId, s.Amount.Amount))
            .ShouldBe([(water.Id, (CategoryId?)null, 600.25m), ((LineId?)null, transport.Id, 400.25m)], ignoreOrder: true);

        void ItShouldStampThePayment() => stored!.ShouldSatisfyAllConditions(
            p => p.CreatedBy.ShouldBe(TestAuditStampFactory.TestUserId),
            p => p.CreatedAt.ShouldNotBeNull(),
            p => p.ModifiedAt.ShouldNotBeNull());
    }

    [Test]
    public async Task NothingThisMonthIsSavedAsAnR0Payment()
    {
        (BudgetAggregate budget, Line water, _, User wilma) = await SaveBudgetWithALineAsync();
        Payment nothing = Payment.RecordNothingThisMonth(budget, water.Id, 5, wilma.Id, somethingRecorded: false).Value;

        await SavePaymentAsync(nothing);
        Payment? stored = await LoadPaymentAsync(nothing.Id);

        ItShouldBeR0OnTheFirstOfTheMonth();
        ItShouldKeepItsOneSplit();

        void ItShouldBeR0OnTheFirstOfTheMonth() => stored.ShouldNotBeNull().ShouldSatisfyAllConditions(
            p => p.IsNothingThisMonth.ShouldBeTrue(),
            p => p.Date.ShouldBe(new DateOnly(budget.Year, 5, 1)),
            p => p.Kind.ShouldBe(PaymentKind.ExpensePayment));

        void ItShouldKeepItsOneSplit() => stored!.Splits.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            s => s.LineId.ShouldBe(water.Id),
            s => s.Amount.Amount.ShouldBe(0m));
    }

    [Test]
    public async Task APaymentIsRemovedForGoodWithItsSplits()
    {
        (BudgetAggregate budget, Line water, _, User wilma) = await SaveBudgetWithALineAsync();
        Payment payment = Payment.Record(budget, new NewPayment(
            PaymentKind.ExpensePayment,
            new DateOnly(budget.Year, 3, 14),
            Money.Create(50m, "ZAR").Value,
            wilma.Id,
            null,
            [new NewPaymentSplit(water.Id, null, Money.Create(50m, "ZAR").Value)])).Value;
        await SavePaymentAsync(payment);

        using (IServiceScope scope = fixture.Services.CreateScope())
        {
            IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
            Payment stored = await context.Payments.SingleAsync(p => p.Id == payment.Id, Cancellation);
            context.Payments.Remove(stored);
            await context.SaveChangesAsync(Cancellation);
        }

        using IServiceScope readScope = fixture.Services.CreateScope();
        MenloDbContext read = readScope.ServiceProvider.GetRequiredService<MenloDbContext>();
        bool paymentExists = await read.Payments.AnyAsync(p => p.Id == payment.Id, Cancellation);
        bool splitExists = await read.Set<PaymentSplit>().AnyAsync(s => s.PaymentId == payment.Id, Cancellation);

        ItShouldBeGone();

        void ItShouldBeGone() => (paymentExists, splitExists).ShouldBe((false, false));
    }

    [Test]
    public async Task ALineWithSplitsOnItCannotBeRemovedFromTheDatabase()
    {
        (BudgetAggregate budget, Line water, _, User wilma) = await SaveBudgetWithALineAsync();
        await SavePaymentAsync(Payment.Record(budget, new NewPayment(
            PaymentKind.ExpensePayment,
            new DateOnly(budget.Year, 3, 14),
            Money.Create(50m, "ZAR").Value,
            wilma.Id,
            null,
            [new NewPaymentSplit(water.Id, null, Money.Create(50m, "ZAR").Value)])).Value);

        using IServiceScope scope = fixture.Services.CreateScope();
        MenloDbContext context = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        Exception? exception = await CatchAsync(async () =>
        {
            context.Set<Line>().Remove(await context.Set<Line>().SingleAsync(l => l.Id == water.Id, Cancellation));
            await context.SaveChangesAsync(Cancellation);
        });

        ItShouldBeRefusedByTheDatabase();

        void ItShouldBeRefusedByTheDatabase() => exception
            .ShouldBeOfType<DbUpdateException>()
            .InnerException.ShouldBeOfType<PostgresException>()
            .SqlState.ShouldBe(PostgresErrorCodes.ForeignKeyViolation);
    }

    [Test]
    public async Task APaymentForAMemberWhoIsNotAUserCannotBeSaved()
    {
        (BudgetAggregate budget, Line water, _, _) = await SaveBudgetWithALineAsync();
        Payment payment = Payment.Record(budget, new NewPayment(
            PaymentKind.ExpensePayment,
            new DateOnly(budget.Year, 3, 14),
            Money.Create(50m, "ZAR").Value,
            UserId.NewId(),
            null,
            [new NewPaymentSplit(water.Id, null, Money.Create(50m, "ZAR").Value)])).Value;

        Exception? exception = await CatchAsync(() => SavePaymentAsync(payment));

        ItShouldBeRefusedByTheDatabase();

        void ItShouldBeRefusedByTheDatabase() => exception
            .ShouldBeOfType<DbUpdateException>()
            .InnerException.ShouldBeOfType<PostgresException>()
            .SqlState.ShouldBe(PostgresErrorCodes.ForeignKeyViolation);
    }

    [Test]
    [Arguments(true, true)]
    [Arguments(false, false)]
    public async Task ASplitWithBothTargetsOrNeitherCannotBeSaved(bool hasLine, bool hasCategory)
    {
        (BudgetAggregate budget, Line water, Category transport, User wilma) = await SaveBudgetWithALineAsync();
        Payment payment = Payment.Record(budget, new NewPayment(
            PaymentKind.ExpensePayment,
            new DateOnly(budget.Year, 3, 14),
            Money.Create(50m, "ZAR").Value,
            wilma.Id,
            null,
            [new NewPaymentSplit(water.Id, null, Money.Create(50m, "ZAR").Value)])).Value;
        await SavePaymentAsync(payment);

        // The domain never builds such a split, so it is written to the table to see the database refuse it
        Exception? exception = await CatchAsync(async () =>
        {
            using IServiceScope scope = fixture.Services.CreateScope();
            MenloDbContext context = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
            Guid? lineId = hasLine ? water.Id.Value : null;
            Guid? categoryId = hasCategory ? transport.Id.Value : null;
            await context.Database.ExecuteSqlAsync(
                $@"INSERT INTO budget.payment_splits (id, payment_id, line_id, category_id, amount)
                   VALUES ({Guid.NewGuid()}, {payment.Id.Value}, {lineId}, {categoryId}, 10)",
                Cancellation);
        });

        ItShouldBeRefusedByTheCheckConstraint();

        void ItShouldBeRefusedByTheCheckConstraint() => exception
            .ShouldBeOfType<PostgresException>()
            .ConstraintName.ShouldBe("ck_payment_splits_one_target");
    }

    [Test]
    public async Task NextYearsCopyIsSavedWithItsLinesPointingAtTheLinesTheyCameFrom()
    {
        int year = fixture.TakeYears(2);
        User wilma = await SaveUserAsync();
        BudgetAggregate budget = BudgetAggregate.Create(year).Value;
        budget.AddPayslip("Main job", wilma.Id, new HashSet<UserId> { wilma.Id });
        Category water = budget.AddCategory("Water", parentId: null).Value;
        Line line = budget.AddLine(
            new NewLine(water.Id, "Municipal water", LineDirection.Expense, LineType.Variable, [new Payer(wilma.Id, 100)], Beneficiary.Household),
            new HashSet<UserId> { wilma.Id },
            new HashSet<BeneficiaryTagId>()).Value;
        budget.Commit(1, [new LineAmount(line.Id, Money.Create(450m, "ZAR").Value)], new DateOnly(year, 1, 1));
        await SaveAsync(budget);

        await SaveAsync(budget.CopyToNextYear().Value);
        BudgetAggregate? stored = await LoadAsync(year + 1);
        Line copy = stored.ShouldNotBeNull().Lines.Single(l => l.Name == "Municipal water");

        ItShouldKeepTheLineItCameFrom();
        ItShouldKeepItsPlan();
        ItShouldKeepThePayslipWithItsNetPay();

        void ItShouldKeepTheLineItCameFrom() => copy.CopiedFromLineId.ShouldBe(line.Id);

        void ItShouldKeepItsPlan() => copy.ShouldSatisfyAllConditions(
            l => l.Changes.ShouldHaveSingleItem().Amount.Amount.ShouldBe(450m),
            l => l.PlannedAmounts.Count.ShouldBe(12));

        void ItShouldKeepThePayslipWithItsNetPay() => stored!.Lines
            .Single(l => l.Id == stored.Payslips.ShouldHaveSingleItem().NetPayLineId)
            .CopiedFromLineId.ShouldBe(budget.Payslips.Single().NetPayLineId);
    }

    [Test]
    public async Task APercentageOfAPayslipsGrossIsSavedWithItsLineAndCarriesToNextYear()
    {
        int year = fixture.TakeYears(2);
        User wilma = await SaveUserAsync();
        BudgetAggregate budget = BudgetAggregate.Create(year).Value;
        Payslip payslip = budget.AddPayslip("Main job", wilma.Id, new HashSet<UserId> { wilma.Id }).Value;
        Category pay = budget.AddCategory("Pay", parentId: null).Value;
        Line AddPayslipLine(string name, PayslipKind kind) => budget.AddLine(
            new NewLine(pay.Id, name, kind == PayslipKind.Earning ? LineDirection.Income : LineDirection.Expense, LineType.Fixed, [], Beneficiary.Household, PayslipId: payslip.Id, PayslipKind: kind),
            new HashSet<UserId> { wilma.Id },
            new HashSet<BeneficiaryTagId>()).Value;
        Line salary = AddPayslipLine("Salary", PayslipKind.Earning);
        Line paye = AddPayslipLine("PAYE", PayslipKind.Tax);
        DateOnly january = new(year, 1, 1);
        budget.Commit(1, [new LineAmount(salary.Id, Money.Create(40_000m, "ZAR").Value)], january);
        budget.SetPercentage(paye.Id, Percentage.Create(18.3333m, PercentageBase.OfPayslip(payslip.Id)).Value, january);
        await SaveAsync(budget);

        await SaveAsync(budget.CopyToNextYear().Value);
        BudgetAggregate? stored = await LoadAsync(year);
        BudgetAggregate? next = await LoadAsync(year + 1);

        ItShouldKeepTheRateAndWhatItPlans();
        ItShouldCarryTheRate();

        void ItShouldKeepTheRateAndWhatItPlans() => stored.ShouldNotBeNull().Lines.Single(l => l.Id == paye.Id).ShouldSatisfyAllConditions(
            l => l.Percentage.ShouldBe(Percentage.Create(18.3333m, PercentageBase.OfPayslip(payslip.Id)).Value),
            l => l.PlannedAmounts.ShouldAllBe(p => p.Amount.Amount == 7_333.32m));

        void ItShouldCarryTheRate() => next.ShouldNotBeNull().Lines.Single(l => l.CopiedFromLineId == paye.Id).ShouldSatisfyAllConditions(
            l => l.Percentage.ShouldBe(Percentage.Create(18.3333m, PercentageBase.OfPayslip(next!.Payslips.Single().Id)).Value),
            l => l.PlannedAmounts.ShouldAllBe(p => p.Amount.Amount == 7_333.32m));
    }

    [Test]
    public async Task AKnownTaxIsSavedWithItsPayslipReplacedRemovedAndCarriedToNextYear()
    {
        int year = fixture.TakeYears(2);
        User wilma = await SaveUserAsync();
        BudgetAggregate budget = BudgetAggregate.Create(year).Value;
        Payslip payslip = budget.AddPayslip("Main job", wilma.Id, new HashSet<UserId> { wilma.Id }).Value;
        Category pay = budget.AddCategory("Pay", parentId: null).Value;
        Line AddPayslipLine(string name, PayslipKind kind, bool isTaxed = true) => budget.AddLine(
            new NewLine(pay.Id, name, kind == PayslipKind.Earning ? LineDirection.Income : LineDirection.Expense, LineType.Fixed, [], Beneficiary.Household, PayslipId: payslip.Id, PayslipKind: kind, IsTaxed: isTaxed),
            new HashSet<UserId> { wilma.Id },
            new HashSet<BeneficiaryTagId>()).Value;
        Line salary = AddPayslipLine("Salary", PayslipKind.Earning);
        Line medical = AddPayslipLine("Company medical", PayslipKind.CompanyContribution, isTaxed: false);
        Line paye = AddPayslipLine("PAYE", PayslipKind.Tax);
        DateOnly january = new(year, 1, 1);
        budget.Commit(1, [new LineAmount(salary.Id, Rand(50_865.50m)), new LineAmount(medical.Id, Rand(2_000m))], january);
        budget.SetKnownTax(payslip.Id, 0, Rand(1m), Rand(48_500m), 18m, null, january);
        budget.SetKnownTax(payslip.Id, 3, Rand(15_000m), Rand(48_500m), 39.1234m, null, january);
        await SaveAsync(budget);
        (await ChangeAsync(year, b => b.SetKnownTax(payslip.Id, 3, Rand(15_000m), Rand(48_500m), 40m, null, january))).IsSuccess.ShouldBeTrue();
        (await ChangeAsync(year, b => b.RemoveKnownTax(payslip.Id, 0, january))).IsSuccess.ShouldBeTrue();

        BudgetAggregate? stored = await LoadAsync(year);
        await SaveAsync(stored.ShouldNotBeNull().CopyToNextYear().Value);
        BudgetAggregate? next = await LoadAsync(year + 1);

        ItShouldKeepTheKnownTaxAndWhatItPlans();
        ItShouldCarryIt();

        void ItShouldKeepTheKnownTaxAndWhatItPlans()
        {
            Payslip kept = stored.Payslips.Single();
            kept.KnownTaxLineId.ShouldBe(paye.Id);
            ItShouldBeFrom(3, kept);
            stored.Lines.Single(l => l.Id == medical.Id).IsTaxed.ShouldBeFalse();
            stored.Lines.Single(l => l.Id == paye.Id).PlannedAmounts.ShouldAllBe(p => p.Amount.Amount == 15_946.20m);
        }

        void ItShouldCarryIt()
        {
            Payslip carried = next.ShouldNotBeNull().Payslips.Single();
            Line tax = next.Lines.Single(l => l.Id == carried.KnownTaxLineId);
            tax.CopiedFromLineId.ShouldBe(paye.Id);
            ItShouldBeFrom(KnownTax.DecemberBefore, carried);
            tax.PlannedAmounts.ShouldAllBe(p => p.Amount.Amount == 15_946.20m);
        }

        static void ItShouldBeFrom(int month, Payslip of) => of.KnownTaxes.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            k => k.Month.ShouldBe(month),
            k => k.Tax.Amount.ShouldBe(15_000m),
            k => k.TaxableIncome.Amount.ShouldBe(48_500m),
            k => k.TopRate.ShouldBe(40m));

        static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;
    }

    [Test]
    public async Task APackageIsSavedWithItsPayslipChangedStoppedAndCarriedToNextYear()
    {
        int year = fixture.TakeYears(2);
        User wilma = await SaveUserAsync();
        BudgetAggregate budget = BudgetAggregate.Create(year).Value;
        Payslip payslip = budget.AddPayslip("Main job", wilma.Id, new HashSet<UserId> { wilma.Id }).Value;
        DateOnly january = new(year, 1, 1);
        budget.SetUpPackage(payslip.Id, SetupWith(new NewPayLine("Cash"), new(new NewPayLine("Provident fund", IsTaxed: false), new PercentOfPackage(4.1234m)), new(new NewPayLine("Funeral"), new FixedFundAmount(Rand(10m)))), january)
            .IsSuccess.ShouldBeTrue();
        budget.TypePackage(payslip.Id, 3, Rand(60_000m), january);
        budget.TypePackage(payslip.Id, 5, Rand(61_000m), january);
        await SaveAsync(budget);
        LineId cash = payslip.CashLineId!.Value;
        LineId provident = payslip.Package!.Funds[0].LineId;
        LineId funeral = payslip.Package.Funds[1].LineId;

        // The funds change places and what they take, and one of them is new
        (await ChangeAsync(year, b => b.SetUpPackage(
            payslip.Id,
            SetupWith(new ExistingPayLine(cash), new(new ExistingPayLine(funeral), new PercentOfPackage(1m)), new(new ExistingPayLine(provident), new FixedFundAmount(Rand(3_000m))), new(new NewPayLine("Disability"), new PercentOfPackage(0.3m))),
            january))).IsSuccess.ShouldBeTrue();
        (await ChangeAsync(year, b => b.TypePackage(payslip.Id, 3, Rand(52_500m), january))).IsSuccess.ShouldBeTrue();
        (await ChangeAsync(year, b => b.RemoveTypedPackage(payslip.Id, 5, january))).IsSuccess.ShouldBeTrue();
        BudgetAggregate stored = (await LoadAsync(year)).ShouldNotBeNull();
        await SaveAsync(stored.CopyToNextYear().Value);
        BudgetAggregate next = (await LoadAsync(year + 1)).ShouldNotBeNull();

        ItShouldKeepThePackageAndWhatItPlans();
        ItShouldCarryIt();
        await ItShouldKeepTheAmountsWhenStoppedAsync();

        void ItShouldKeepThePackageAndWhatItPlans()
        {
            PackagePay package = stored.Payslips.Single().Package.ShouldNotBeNull();
            package.CashLineId.ShouldBe(cash);
            package.Funds.Select(fund => (fund.Percentage, fund.Amount?.Amount)).ShouldBe([(1m, null), (null, 3_000m), (0.3m, null)]);
            package.Funds.Take(2).Select(fund => fund.LineId).ShouldBe([funeral, provident]);
            package.TypedPackages.Select(typed => (typed.Month, typed.Amount.Amount)).ShouldBe([(0, 50_000m), (3, 52_500m)]);
            Planned(stored, cash).ShouldBe([46_350m, 46_350m, .. Enumerable.Repeat(48_817.50m, 10)]);
        }

        void ItShouldCarryIt()
        {
            PackagePay package = next.Payslips.Single().Package.ShouldNotBeNull();
            TypedPackage typed = package.TypedPackages.ShouldHaveSingleItem();
            typed.Month.ShouldBe(TypedPackage.DecemberBefore);
            typed.Amount.Amount.ShouldBe(52_500m);
            package.Funds.Count.ShouldBe(3);
            Planned(next, package.CashLineId).ShouldAllBe(amount => amount == 48_817.50m);
        }

        async Task ItShouldKeepTheAmountsWhenStoppedAsync()
        {
            (await ChangeAsync(year, b => b.StopPay(payslip.Id, january))).IsSuccess.ShouldBeTrue();
            BudgetAggregate stopped = (await LoadAsync(year)).ShouldNotBeNull();
            stopped.Payslips.Single().ShouldSatisfyAllConditions(
                p => p.Package.ShouldBeNull(),
                p => p.Funds.ShouldBeEmpty(),
                p => p.TypedPackages.ShouldBeEmpty());
            Planned(stopped, cash).ShouldBe([46_350m, 46_350m, .. Enumerable.Repeat(48_817.50m, 10)]);
        }

        static PackageSetup SetupWith(PayLineChoice cash, params IReadOnlyList<FundSetup> funds) => new(cash, funds, new TypedPackage(0, Rand(50_000m)));

        static List<decimal> Planned(BudgetAggregate of, LineId lineId) =>
            [.. of.Lines.Single(l => l.Id == lineId).PlannedAmounts.OrderBy(p => p.Month).Select(p => p.Amount.Amount)];

        static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;
    }

    [Test]
    public async Task AnHourlyRateIsSavedWithItsPayslipChangedCarriedToNextYearAndStopped()
    {
        int year = fixture.TakeYears(2);
        User wilma = await SaveUserAsync();
        BudgetAggregate budget = BudgetAggregate.Create(year).Value;
        Payslip payslip = budget.AddPayslip("Consulting", wilma.Id, new HashSet<UserId> { wilma.Id }).Value;
        DateOnly january = new(year, 1, 1);
        budget.SetUpHourlyPay(payslip.Id, new HourlySetup(new NewPayLine("Wages"), new HourlyRate(0, Rand(400m)), 80m), january).IsSuccess.ShouldBeTrue();
        budget.TypeHourlyRate(payslip.Id, 5, Rand(500m), january);
        await SaveAsync(budget);
        LineId wages = payslip.HourlyLineId!.Value;

        (await ChangeAsync(year, b => b.SetPaidHours(payslip.Id, new Dictionary<int, decimal> { [2] = 7.25m, [3] = 0m }, january))).IsSuccess.ShouldBeTrue();
        (await ChangeAsync(year, b => b.TypeHourlyRate(payslip.Id, 4, Rand(420m), january))).IsSuccess.ShouldBeTrue();
        (await ChangeAsync(year, b => b.RemoveHourlyRate(payslip.Id, 5, january))).IsSuccess.ShouldBeTrue();
        BudgetAggregate stored = (await LoadAsync(year)).ShouldNotBeNull();
        await SaveAsync(stored.CopyToNextYear().Value);
        HourlyPay next = (await LoadAsync(year + 1)).ShouldNotBeNull().Payslips.Single().Hourly.ShouldNotBeNull();
        (await ChangeAsync(year, b => b.StopPay(payslip.Id, january))).IsSuccess.ShouldBeTrue();
        Payslip stopped = (await LoadAsync(year)).ShouldNotBeNull().Payslips.Single();

        HourlyPay hourly = stored.Payslips.Single().Hourly.ShouldNotBeNull();
        hourly.LineId.ShouldBe(wages);
        hourly.Rates.Select(rate => (rate.Month, rate.Amount.Amount)).ShouldBe([(0, 400m), (4, 420m)]);
        hourly.Hours.ShouldBe([80m, 7.25m, 0m, .. Enumerable.Repeat(80m, 9)]);
        next.Rates.ShouldHaveSingleItem().Amount.Amount.ShouldBe(420m);
        next.Hours.ShouldBe(hourly.Hours);
        stopped.ShouldSatisfyAllConditions(p => p.Pay.ShouldBeNull(), p => p.HourlyRates.ShouldBeEmpty(), p => p.PaidHours.ShouldBeEmpty());

        static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;
    }

    [Test]
    public async Task APercentageOfAnotherLineIsSavedWithItsLineAndFollowsItsBaseInNextYear()
    {
        int year = fixture.TakeYears(2);
        BudgetAggregate budget = BudgetAggregate.Create(year).Value;
        Category category = budget.AddCategory("Giving", parentId: null).Value;
        User wilma = await SaveUserAsync();
        Line AddLine(string name) => budget.AddLine(
            new NewLine(category.Id, name, LineDirection.Expense, LineType.Fixed, [new Payer(wilma.Id, 100)], Beneficiary.Household),
            new HashSet<UserId> { wilma.Id },
            new HashSet<BeneficiaryTagId>()).Value;
        Line rent = AddLine("Rent");
        Line tithe = AddLine("Tithe");
        DateOnly january = new(year, 1, 1);
        budget.Commit(1, [new LineAmount(rent.Id, Money.Create(10_000m, "ZAR").Value)], january);
        budget.SetPercentage(tithe.Id, Percentage.Create(10m, PercentageBase.OfLine(rent.Id)).Value, january);
        await SaveAsync(budget);

        await SaveAsync(budget.CopyToNextYear().Value);
        BudgetAggregate? stored = await LoadAsync(year);
        BudgetAggregate? next = await LoadAsync(year + 1);

        ItShouldKeepThePercentageAndWhatItPlans();
        ItShouldFollowNextYearsCopyOfItsBase();

        void ItShouldKeepThePercentageAndWhatItPlans() => stored.ShouldNotBeNull().Lines.Single(l => l.Id == tithe.Id).ShouldSatisfyAllConditions(
            l => l.Percentage.ShouldBe(Percentage.Create(10m, PercentageBase.OfLine(rent.Id)).Value),
            l => l.PlannedAmounts.ShouldAllBe(p => p.Amount.Amount == 1_000m));

        void ItShouldFollowNextYearsCopyOfItsBase() => next.ShouldNotBeNull().Lines.Single(l => l.CopiedFromLineId == tithe.Id).ShouldSatisfyAllConditions(
            l => l.Percentage.ShouldBe(Percentage.Create(10m, PercentageBase.OfLine(next.Lines.Single(r => r.CopiedFromLineId == rent.Id).Id)).Value),
            l => l.PlannedAmounts.ShouldAllBe(p => p.Amount.Amount == 1_000m));
    }

    [Test]
    public async Task ACopyForgetsTheLineItCameFromWhenThatLineIsRemoved()
    {
        int year = fixture.TakeYears(2);
        (BudgetAggregate budget, Line water, _, _) = await SaveBudgetWithALineAsync(year);
        await SaveAsync(budget.CopyToNextYear().Value);

        await ChangeAsync(year, b => b.RemoveLine(water.Id, hasPayments: false, hasFrozenPlannedAmount: false));
        BudgetAggregate? next = await LoadAsync(year + 1);

        ItShouldKeepTheCopy();

        void ItShouldKeepTheCopy() => next.ShouldNotBeNull().Lines.ShouldHaveSingleItem()
            .CopiedFromLineId.ShouldBeNull();
    }

    [Test]
    public async Task ALineIsFollowedBackAcrossYearsThroughTheLinesItWasCopiedFrom()
    {
        int year = fixture.TakeYears(3);
        (BudgetAggregate first, Line water, _, User wilma) = await SaveBudgetWithALineAsync(year);
        await ChangeAsync(year, b => b.Commit(1, [new LineAmount(water.Id, Money.Create(300m, "ZAR").Value)], new DateOnly(year, 1, 1)));
        BudgetAggregate second = (await LoadAsync(year))!.CopyToNextYear().Value;
        await SaveAsync(second);
        BudgetAggregate third = second.CopyToNextYear().Value;
        await SaveAsync(third);
        await SavePaymentAsync(Payment.Record(first, WaterPayment(first, water, wilma, 3, 350m)).Value);
        await SavePaymentAsync(Payment.Record(third, WaterPayment(third, third.Lines.Single(), wilma, 4, 500m)).Value);

        LineHistory? history = await ReadHistoryAsync(third.Lines.Single().Id);

        ItShouldReachBackThroughEveryYear();
        ItShouldLoadEachYearsPlanAndRecordedActuals();

        void ItShouldReachBackThroughEveryYear() => history.ShouldNotBeNull().Years
            .Select(y => y.Year).ShouldBe([year + 2, year + 1, year]);

        void ItShouldLoadEachYearsPlanAndRecordedActuals() => history!.ShouldSatisfyAllConditions(
            h => h.Years[2].Months[2].Planned.Amount.ShouldBe(300m),
            h => h.Years[2].Months[2].Actual!.Value.Amount.ShouldBe(350m),
            h => h.Years[1].Months[2].Planned.Amount.ShouldBe(300m),
            h => h.Years[1].Months.ShouldAllBe(m => m.Actual == null),
            h => h.Years[0].Months[3].Actual!.Value.Amount.ShouldBe(500m));
    }

    [Test]
    public async Task ALineWithNoEarlierLineIsItsOwnHistory()
    {
        (BudgetAggregate budget, Line water, _, _) = await SaveBudgetWithALineAsync();

        LineHistory? history = await ReadHistoryAsync(water.Id);

        history.ShouldNotBeNull().Years.ShouldHaveSingleItem().Year.ShouldBe(budget.Year);
    }

    [Test]
    public async Task ALineRemovedAndAddedAgainEndsTheChainWithoutFailing()
    {
        int year = fixture.TakeYears(2);
        (BudgetAggregate first, Line water, _, _) = await SaveBudgetWithALineAsync(year);
        BudgetAggregate second = first.CopyToNextYear().Value;
        await SaveAsync(second);
        await ChangeAsync(year, b => b.RemoveLine(water.Id, hasPayments: false, hasFrozenPlannedAmount: false));

        LineHistory? history = await ReadHistoryAsync(second.Lines.Single().Id);

        history.ShouldNotBeNull().Years.ShouldHaveSingleItem().Year.ShouldBe(year + 1);
    }

    [Test]
    public async Task ALineNoBudgetHasHasNoHistory()
    {
        LineHistory? history = await ReadHistoryAsync(LineId.NewId());

        history.ShouldBeNull();
    }

    private async Task<LineHistory?> ReadHistoryAsync(LineId lineId)
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        return await context.ReadLineHistoryAsync(lineId, Cancellation);
    }

    private static NewPayment WaterPayment(BudgetAggregate budget, Line line, User member, int month, decimal amount) => new(
        PaymentKind.ExpensePayment,
        new DateOnly(budget.Year, month, 10),
        Money.Create(amount, "ZAR").Value,
        member.Id,
        null,
        [new NewPaymentSplit(line.Id, null, Money.Create(amount, "ZAR").Value)]);

    [Test]
    public async Task HowYearCopyRaisedALineIsSavedWithNextYearsBudgetAndLoadedWithIt()
    {
        int year = fixture.TakeYears(2);
        User anna = await SaveUserAsync();
        HashSet<UserId> members = [anna.Id];
        DateOnly january = new(year, 1, 1);
        BudgetAggregate budget = BudgetAggregate.Create(year).Value;
        Category home = budget.AddCategory("Home", parentId: null).Value;
        Line groceries = AddLine("Groceries", LineType.Fixed);
        Line service = AddLine("Car service", LineType.Event);
        Line insurance = AddLine("Insurance", LineType.Fixed);
        budget.Commit(1, [new LineAmount(groceries.Id, Rand(6000m)), new LineAmount(insurance.Id, Rand(1200m))], january);
        budget.SetEventAmount(service.Id, 3, Rand(4000m), january);
        Trigger school = budget.AddTrigger("New school", 8, january).Value;
        budget.AddConditionalChange(groceries.Id, school.Id, null, Rand(200m), january);
        budget.FollowInflation(groceries.Id, true).IsSuccess.ShouldBeTrue();
        budget.FollowInflation(service.Id, true).IsSuccess.ShouldBeTrue();
        await SaveAsync(budget);

        await SaveAsync(budget.CopyToNextYear([new TriggerChoice(school.Id, true)], inflation: 5.25m).Value);
        BudgetAggregate thisYear = (await LoadAsync(year)).ShouldNotBeNull();
        BudgetAggregate next = (await LoadAsync(year + 1)).ShouldNotBeNull();

        thisYear.Lines.Where(l => l.FollowsInflation).Select(l => l.Name).ShouldBe(["Groceries", "Car service"], ignoreOrder: true);
        next.Lines.Where(l => l.FollowsInflation).Select(l => l.Name).ShouldBe(["Groceries", "Car service"], ignoreOrder: true);
        Line raised = next.Lines.Single(l => l.Name == "Groceries");
        raised.Changes.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            c => c.Amount.ShouldBe(Rand(6525.50m)),
            c => c.Rise.ShouldNotBeNull().From.ShouldBe(Rand(6200m)),
            c => c.Rise!.Percent.ShouldBe(5.25m));
        raised.FoldedBase.ShouldNotBeNull().FollowedInflation.ShouldBeTrue();
        next.Lines.Single(l => l.Name == "Car service").EventAmounts.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            e => e.Amount.ShouldBe(Rand(4210m)),
            e => e.Rise.ShouldNotBeNull().From.ShouldBe(Rand(4000m)));
        next.Lines.Single(l => l.Name == "Insurance").Changes.Single().Rise.ShouldBeNull();

        Line AddLine(string name, LineType type) => budget.AddLine(
            new NewLine(home.Id, name, LineDirection.Expense, type, [new Payer(anna.Id, 100)], Beneficiary.Household),
            members,
            new HashSet<BeneficiaryTagId>()).Value;

        static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;
    }

    [Test]
    public async Task ALineCopiedWithoutAnInflationFigureIsLoadedAsOneThatFollowed()
    {
        int year = fixture.TakeYears(2);
        User anna = await SaveUserAsync();
        BudgetAggregate budget = BudgetAggregate.Create(year).Value;
        Category home = budget.AddCategory("Home", parentId: null).Value;
        Line groceries = budget.AddLine(
            new NewLine(home.Id, "Groceries", LineDirection.Expense, LineType.Fixed, [new Payer(anna.Id, 100)], Beneficiary.Household),
            new HashSet<UserId> { anna.Id },
            new HashSet<BeneficiaryTagId>()).Value;
        budget.FollowInflation(groceries.Id, true);
        await SaveAsync(budget);

        await SaveAsync(budget.CopyToNextYear().Value);

        (await LoadAsync(year + 1)).ShouldNotBeNull().Lines.Single().Changes.Single().Rise.ShouldNotBeNull().Percent.ShouldBeNull();
    }

    [Test]
    public async Task WhatYearCopyFoldedIsSavedWithNextYearsBudgetLoadedWithItAndDeletedWithIt()
    {
        int year = fixture.TakeYears(2);
        User anna = await SaveUserAsync();
        User ben = await SaveUserAsync();
        RentalUnit flat = RentalUnit.Create($"Garden flat {Guid.NewGuid():N}").Value;
        await SaveRentalUnitAsync(flat);
        HashSet<UserId> members = [anna.Id, ben.Id];
        HashSet<RentalUnitId> units = [flat.Id];
        DateOnly january = new(year, 1, 1);

        BudgetAggregate budget = BudgetAggregate.Create(year).Value;
        Category home = budget.AddCategory("Home", parentId: null).Value;
        Line rates = budget.AddLine(
            new NewLine(home.Id, "Rates", LineDirection.Expense, LineType.Fixed, [new Payer(anna.Id, 100)], Beneficiary.Household),
            members,
            new HashSet<BeneficiaryTagId>()).Value;
        budget.Commit(1, [new LineAmount(rates.Id, Money.Create(1000m, "ZAR").Value)], january);
        Trigger school = budget.AddTrigger("New school", 8, january).Value;
        budget.AddConditionalChange(rates.Id, school.Id, 10m, null, january);
        budget.AddTriggeredPayers(rates.Id, school.Id, [new Payer(anna.Id, 60), new Payer(ben.Id, 40)], january, members);
        budget.SetRentalShare(rates.Id, flat.Id, 2, 10m, january, units);
        budget.AddTriggeredRentalShare(rates.Id, school.Id, flat.Id, 25m, january, units);
        Proposal proposal = budget.CreateProposal("Ideas").Value;
        budget.StageConditionalChange(proposal.Id, rates.Id, school.Id, 5m, null);
        budget.StageTriggeredPayers(proposal.Id, rates.Id, school.Id, [new Payer(anna.Id, 30), new Payer(ben.Id, 70)], members).IsSuccess.ShouldBeTrue();
        budget.StageTriggeredRentalShare(proposal.Id, rates.Id, school.Id, flat.Id, 15m, january, units).IsSuccess.ShouldBeTrue();
        await SaveAsync(budget);

        BudgetAggregate next = budget.CopyToNextYear([new TriggerChoice(school.Id, true)]).Value;
        await SaveAsync(next);
        BudgetAggregate? stored = await LoadAsync(year + 1);
        Line copy = stored.ShouldNotBeNull().Lines.Single();
        FoldedTrigger folded = stored.FoldedTriggers.ShouldHaveSingleItem();

        ItShouldLoadTheFoldedTriggerWithTheBudget();
        ItShouldLoadTheEffectOnTheLine();
        ItShouldLoadWhatTheLineStartedFrom();
        ItShouldLoadTheDismissedProposalChanges();
        ItShouldStampTheRecords();
        await ItShouldDeleteEveryRecordWithTheBudget();

        void ItShouldLoadTheFoldedTriggerWithTheBudget() => folded.ShouldSatisfyAllConditions(
            f => f.Name.ShouldBe("New school"),
            f => f.ExpectedMonth.ShouldBe(8),
            f => f.SourceTriggerId.ShouldBe(school.Id),
            f => f.BudgetId.ShouldBe(next.Id));

        void ItShouldLoadTheEffectOnTheLine()
        {
            FoldedLineEffect effect = copy.FoldedEffects.ShouldHaveSingleItem();
            effect.FoldedTriggerId.ShouldBe(folded.Id);
            effect.ConditionalChanges.ShouldHaveSingleItem().ShouldSatisfyAllConditions(c => c.Position.ShouldBe(0), c => c.Percent.ShouldBe(10m), c => c.Amount.ShouldBeNull());
            effect.PayerChanges.ShouldHaveSingleItem().Payers.ShouldBe([new Payer(anna.Id, 60), new Payer(ben.Id, 40)], ignoreOrder: true);
            effect.RentalShares.ShouldHaveSingleItem().ShouldSatisfyAllConditions(s => s.RentalUnitId.ShouldBe(flat.Id), s => s.Percent.ShouldBe(25m));
        }

        void ItShouldLoadWhatTheLineStartedFrom() => copy.FoldedBase.ShouldNotBeNull().ShouldSatisfyAllConditions(
            b => b.UnfoldedBaseline.ShouldBe(Money.Create(1000m, "ZAR").Value),
            b => b.FoldedBaseline.ShouldBe(Money.Create(1100m, "ZAR").Value),
            b => b.UnfoldedPayers.ShouldBe([new Payer(anna.Id, 100)]),
            b => b.FoldedPayers.ShouldBe([new Payer(anna.Id, 60), new Payer(ben.Id, 40)], ignoreOrder: true),
            b => b.UnfoldedRentalShares.ShouldBe(new Dictionary<RentalUnitId, decimal> { [flat.Id] = 10m }),
            b => b.FoldedRentalShares.ShouldBe(new Dictionary<RentalUnitId, decimal> { [flat.Id] = 25m }));

        void ItShouldLoadTheDismissedProposalChanges()
        {
            FoldedProposalChange[] dismissed = [.. stored.FoldedProposalChanges.OrderBy(c => c.Position)];
            dismissed.ShouldAllBe(c => c.ProposalId == stored.Proposals.Single().Id && c.LineId == copy.Id && c.FoldedTriggerId == folded.Id);
            dismissed.Select(c => (c.Position, c.Kind, c.Percent, c.RentalUnitId)).ShouldBe(
            [
                (1, ProposalChangeKind.ConditionalChange, 5m, null),
                (2, ProposalChangeKind.TriggeredPayers, null, null),
                (3, ProposalChangeKind.TriggeredRentalShare, 15m, flat.Id)
            ]);
            dismissed[1].Payers.ShouldBe([new Payer(anna.Id, 30), new Payer(ben.Id, 70)], ignoreOrder: true);
        }

        void ItShouldStampTheRecords() => folded.ShouldSatisfyAllConditions(
            f => f.CreatedBy.ShouldBe(TestAuditStampFactory.TestUserId),
            f => f.CreatedAt.ShouldNotBeNull());

        async Task ItShouldDeleteEveryRecordWithTheBudget()
        {
            (await CountFoldedRowsAsync()).ShouldBeGreaterThan(0);

            using (IServiceScope scope = fixture.Services.CreateScope())
            {
                IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
                BudgetAggregate toDelete = await context.Budgets.SingleAsync(b => b.Year == year + 1, Cancellation);

                // As the budget's delete does: the lines go first, since they sit in categories
                foreach (Line line in toDelete.Lines)
                {
                    context.Entry(line).State = EntityState.Deleted;
                }

                context.Budgets.Remove(toDelete);
                await context.SaveChangesAsync(Cancellation);
            }

            (await CountFoldedRowsAsync(next.Id)).ShouldBe(0);
        }
    }

    private async Task<long> CountFoldedRowsAsync(BudgetId? budgetId = null)
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        Guid id = budgetId?.Value ?? Guid.Empty;
        return await context.Database.SqlQuery<long>(
            $"""
            SELECT (SELECT count(*) FROM budget.folded_triggers WHERE budget_id = {id} OR {id} = '00000000-0000-0000-0000-000000000000')
                 + (SELECT count(*) FROM budget.folded_proposal_changes WHERE budget_id = {id} OR {id} = '00000000-0000-0000-0000-000000000000')
                 + (SELECT count(*) FROM budget.line_folded_effects e JOIN budget.lines l ON l.id = e.line_id WHERE l.budget_id = {id} OR {id} = '00000000-0000-0000-0000-000000000000')
                 + (SELECT count(*) FROM budget.line_folded_effect_changes c JOIN budget.lines l ON l.id = c.line_id WHERE l.budget_id = {id} OR {id} = '00000000-0000-0000-0000-000000000000')
                 + (SELECT count(*) FROM budget.line_folded_effect_payers c JOIN budget.lines l ON l.id = c.line_id WHERE l.budget_id = {id} OR {id} = '00000000-0000-0000-0000-000000000000')
                 + (SELECT count(*) FROM budget.line_folded_effect_shares c JOIN budget.lines l ON l.id = c.line_id WHERE l.budget_id = {id} OR {id} = '00000000-0000-0000-0000-000000000000')
                 + (SELECT count(*) FROM budget.line_folded_bases c JOIN budget.lines l ON l.id = c.id WHERE l.budget_id = {id} OR {id} = '00000000-0000-0000-0000-000000000000')
                 + (SELECT count(*) FROM budget.line_folded_base_payers c JOIN budget.lines l ON l.id = c.line_id WHERE l.budget_id = {id} OR {id} = '00000000-0000-0000-0000-000000000000')
                 + (SELECT count(*) FROM budget.line_folded_base_shares c JOIN budget.lines l ON l.id = c.line_id WHERE l.budget_id = {id} OR {id} = '00000000-0000-0000-0000-000000000000')
                 AS "Value"
            """).SingleAsync(Cancellation);
    }

    private async Task SaveRentalUnitAsync(RentalUnit unit)
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        context.RentalUnits.Add(unit);
        await context.SaveChangesAsync(Cancellation);
    }

    private async Task<(BudgetAggregate Budget, Line Water, Category Transport, User Member)> SaveBudgetWithALineAsync(int? year = null)
    {
        User wilma = await SaveUserAsync();
        BudgetAggregate budget = BudgetAggregate.Create(year ?? fixture.TakeYears()).Value;
        Category water = budget.AddCategory("Water", parentId: null).Value;
        Category transport = budget.AddCategory("Transport", parentId: null).Value;
        Line line = budget.AddLine(
            new NewLine(water.Id, "Municipal water", LineDirection.Expense, LineType.Variable, [new Payer(wilma.Id, 100)], Beneficiary.Household),
            new HashSet<UserId> { wilma.Id },
            new HashSet<BeneficiaryTagId>()).Value;
        await SaveAsync(budget);
        return (budget, line, transport, wilma);
    }

    private async Task SavePaymentAsync(Payment payment)
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        context.Payments.Add(payment);
        await context.SaveChangesAsync(Cancellation);
    }

    private async Task<Payment?> LoadPaymentAsync(PaymentId id)
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        return await context.Payments.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, Cancellation);
    }

    private async Task<User> SaveUserAsync()
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        IUserContext context = scope.ServiceProvider.GetRequiredService<IUserContext>();
        User user = User.Create(
                new ExternalUserId($"external-{Guid.NewGuid():N}"),
                $"test-{Guid.NewGuid():N}@menlo.app",
                "Budget Test Member",
                TestClock.Start)
            .Value;
        context.Users.Add(user);
        await context.SaveChangesAsync(Cancellation);
        return user;
    }

    private async Task<BeneficiaryTag> SaveTagAsync(string name)
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        BeneficiaryTag tag = BeneficiaryTag.Create(name).Value;
        context.BeneficiaryTags.Add(tag);
        await context.SaveChangesAsync(Cancellation);
        return tag;
    }

    private static async Task<Exception?> CatchAsync(Func<Task> action)
    {
        try
        {
            await action();
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private async Task SaveAsync(BudgetAggregate budget)
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        context.Budgets.Add(budget);
        await context.SaveChangesAsync(Cancellation);
    }

    private async Task<T> ChangeAsync<T>(int year, Func<BudgetAggregate, T> change)
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        BudgetAggregate budget = await context.Budgets.SingleAsync(b => b.Year == year, Cancellation);
        T changed = change(budget);
        await context.SaveChangesAsync(Cancellation);
        return changed;
    }

    private async Task<BudgetAggregate?> LoadAsync(int year)
    {
        using IServiceScope scope = fixture.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        return await context.Budgets.AsNoTracking().SingleOrDefaultAsync(b => b.Year == year, Cancellation);
    }
}
