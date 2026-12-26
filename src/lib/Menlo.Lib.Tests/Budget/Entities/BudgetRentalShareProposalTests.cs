using CSharpFunctionalExtensions;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Shouldly;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Lib.Tests.Budget.Entities;

/// <summary>
/// A rental unit's share of a line staged into a proposal: staged, previewed, clashing, committed and carried by year
/// copy, with the current month pinned to May 2027.
/// </summary>
public sealed class BudgetRentalShareProposalTests
{
    private static readonly UserId Anna = UserId.NewId();
    private static readonly RentalUnitId Flat = RentalUnitId.NewId();
    private static readonly RentalUnitId Cottage = RentalUnitId.NewId();
    private static readonly DateOnly May2027 = new(2027, 5, 1);
    private static readonly DateOnly August2027 = new(2027, 8, 1);

    private static IReadOnlySet<UserId> Members { get; } = new HashSet<UserId> { Anna };

    private static IReadOnlySet<BeneficiaryTagId> Tags { get; } = new HashSet<BeneficiaryTagId>();

    private static IReadOnlySet<RentalUnitId> Units { get; } = new HashSet<RentalUnitId> { Flat, Cottage };

    // ---- staging

    [Test]
    public void AShareIsStagedAndTheSameLineUnitAndMonthAgainReplacesIt()
    {
        Fixture f = NewFixture();

        ProposalChange first = Stage(f, f.Rates.Id, Flat, 6, 30m).Value;
        ProposalChange again = Stage(f, f.Rates.Id, Flat, 6, 40m).Value;
        Stage(f, f.Rates.Id, Cottage, 6, 20m).IsSuccess.ShouldBeTrue();
        Stage(f, f.Rates.Id, Flat, 9, 0m).IsSuccess.ShouldBeTrue();

        again.Id.ShouldBe(first.Id);
        f.Proposal.Changes.Select(c => (c.Kind, c.LineId, c.RentalUnitId, c.Month, c.Percent)).ShouldBe(
        [
            (ProposalChangeKind.RentalShareChange, f.Rates.Id, Flat, 6, 40m),
            (ProposalChangeKind.RentalShareChange, f.Rates.Id, Cottage, 6, 20m),
            (ProposalChangeKind.RentalShareChange, f.Rates.Id, Flat, 9, 0m)
        ]);
        f.Rates.RentalShares.ShouldBeEmpty();
    }

    [Test]
    public void AShareIsRefusedForTheReasonsThePlansOwnIsOtherThanAFrozenMonth()
    {
        Fixture f = NewFixture();
        LineId gym = StageNew(f, "Gym", LineDirection.Expense);
        LineId bonus = StageNew(f, "Bonus", LineDirection.Income);

        f.Budget.StageRentalShare(ProposalId.NewId(), f.Rates.Id, Flat, 6, 30m, May2027, Units).Error.ShouldBeOfType<ProposalNotFoundError>();
        foreach (LineId line in new[] { f.Rates.Id, gym })
        {
            Stage(f, line, Flat, 0, 30m).Error.ShouldBeOfType<InvalidMonthError>();
            Stage(f, line, Flat, 13, 30m).Error.ShouldBeOfType<InvalidMonthError>();
            Stage(f, line, Flat, 6, -1m).Error.ShouldBeOfType<InvalidRentalShareError>();
            Stage(f, line, Flat, 6, 101m).Error.ShouldBeOfType<InvalidRentalShareError>();
            Stage(f, line, RentalUnitId.NewId(), 6, 30m).Error.ShouldBeOfType<RentalUnitNotFoundError>();
        }

        Stage(f, LineId.NewId(), Flat, 6, 30m).Error.ShouldBeOfType<LineNotFoundError>();
        Stage(f, f.Rent.Id, Flat, 6, 30m).Error.ShouldBeOfType<RentalShareNotExpenseError>();
        Stage(f, bonus, Flat, 6, 30m).Error.ShouldBeOfType<RentalShareNotExpenseError>();
        f.Proposal.Changes.Count.ShouldBe(2);
        Stage(f, f.Rates.Id, Flat, 2, 30m).IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void TheHundredPercentRuleCountsTheProposalsOtherShares()
    {
        Fixture f = NewFixture();
        f.Budget.SetRentalShare(f.Rates.Id, Flat, 5, 60m, May2027, Units);

        Stage(f, f.Rates.Id, Cottage, 6, 50m).Error.ShouldBeOfType<InvalidRentalShareError>();
        Stage(f, f.Rates.Id, Flat, 6, 30m).IsSuccess.ShouldBeTrue();
        Stage(f, f.Rates.Id, Cottage, 6, 50m).IsSuccess.ShouldBeTrue();
        Stage(f, f.Rates.Id, Cottage, 6, 70m).IsSuccess.ShouldBeTrue();
        Stage(f, f.Rates.Id, Cottage, 6, 71m).Error.ShouldBeOfType<InvalidRentalShareError>();
        Stage(f, f.Rates.Id, Flat, 8, 31m).Error.ShouldBeOfType<InvalidRentalShareError>();

        f.Proposal.Changes.Select(c => c.Percent).ShouldBe([30m, 70m]);
    }

    // ---- preview

    [Test]
    public void ThePreviewMovesTheUnitsShareAndProfitAndKeepsTheStoredOnesBeside()
    {
        Fixture f = NewFixture();
        f.Budget.SetRentalShare(f.Rates.Id, Flat, 5, 10m, May2027, Units);
        Stage(f, f.Rates.Id, Flat, 7, 30m);

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id], May2027).Value;
        RentalView view = RentalView.Of(2027, Flat, f.Budget.Lines, Actuals.None, May2027, preview: preview);

        PreviewedLine rates = preview.Lines.ShouldHaveSingleItem();
        rates.Months.ShouldAllBe(m => !m.IsProposed);
        PercentsOf(rates, Flat).ShouldBe([0m, 0m, 0m, 0m, 10m, 10m, 30m, 30m, 30m, 30m, 30m, 30m]);
        view.Months[5].ShouldSatisfyAllConditions(
            m => m.ExpensesPlanned.ShouldBe(100m),
            m => m.StoredProfitPlanned.ShouldBeNull());
        view.Months[6].ShouldSatisfyAllConditions(
            m => m.ExpensesPlanned.ShouldBe(300m),
            m => m.ProfitPlanned.ShouldBe(1_200m),
            m => m.StoredExpensesPlanned.ShouldBe(100m),
            m => m.StoredProfitPlanned.ShouldBe(1_400m));
        ViewLine member = MemberLines(f, preview).Single(l => l.LineId == f.Rates.Id);
        member.Planned.ShouldBe(MemberLines(f, null).Single(l => l.LineId == f.Rates.Id).Planned);
        member.StoredPlanned.ShouldBeNull();
    }

    [Test]
    public void ALineSharedWithAUnitForTheFirstTimeComesIntoItsViewAndANewLineToo()
    {
        Fixture f = NewFixture();
        LineId gym = StageNew(f, "Gym", LineDirection.Expense);
        f.Budget.StageDatedChange(f.Proposal.Id, gym, 6, Rand(400)).IsSuccess.ShouldBeTrue();
        Stage(f, gym, Flat, 7, 50m).IsSuccess.ShouldBeTrue();
        Stage(f, f.Rates.Id, Flat, 9, 25m).IsSuccess.ShouldBeTrue();

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id], May2027).Value;
        RentalView before = RentalView.Of(2027, Flat, f.Budget.Lines, Actuals.None, May2027);
        RentalView view = RentalView.Of(2027, Flat, f.Budget.Lines, Actuals.None, May2027, preview: preview);

        before.Lines.Select(l => l.Name).ShouldBe(["Rent"]);
        view.Lines.Select(l => (l.Name, l.ProposalId)).ShouldBe([("Rent", null), ("Gym", f.Proposal.Id), ("Rates", null)]);
        view.Months.Select(m => m.ExpensesPlanned).ShouldBe([0m, 0m, 0m, 0m, 0m, 0m, 200m, 200m, 450m, 450m, 450m, 450m]);
        view.Months[8].StoredProfitPlanned.ShouldBe(1_500m);
        view.Lines[1].StoredPlanned.ShouldNotBeNull().ShouldAllBe(a => a == 0m);
    }

    [Test]
    public void AShareStagedForAMonthThatHasPassedStartsInTheCurrentMonthInPreviewAndCommit()
    {
        Fixture f = NewFixture();
        Stage(f, f.Rates.Id, Flat, 6, 30m);

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id], August2027).Value;
        f.Budget.CommitProposal(f.Proposal.Id, August2027).IsSuccess.ShouldBeTrue();

        PercentsOf(preview.Lines.Single(), Flat).ShouldBe([0m, 0m, 0m, 0m, 0m, 0m, 0m, 30m, 30m, 30m, 30m, 30m]);
        RentalShare share = f.Rates.RentalShares.ShouldHaveSingleItem();
        (share.RentalUnitId, share.FromMonth, share.Percent).ShouldBe((Flat, 8, 30m));
    }

    // ---- conflicts

    [Test]
    public void TwoRentalSharesOfALineClashInAMonthTheyShareEvenForDifferentUnits()
    {
        Fixture f = NewFixture();
        Proposal other = f.Budget.CreateProposal("Cottage").Value;
        Stage(f, f.Rates.Id, Flat, 6, 30m);
        f.Budget.StageRentalShare(other.Id, f.Rates.Id, Cottage, 9, 20m, May2027, Units);

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id, other.Id], May2027).Value;

        preview.Proposals[0].Conflict.ShouldBeNull();
        preview.Proposals[1].Conflict.ShouldNotBeNull().ProposalId.ShouldBe(f.Proposal.Id);
        PercentsOf(preview.Lines.Single(), Cottage).ShouldAllBe(p => p == 0m);
    }

    [Test]
    public void AShareDoesNotClashWithAnAmountOrWhoPaysOnTheSameLine()
    {
        Fixture f = NewFixture();
        Proposal other = f.Budget.CreateProposal("Dearer").Value;
        Stage(f, f.Rates.Id, Flat, 6, 30m);
        f.Budget.StageDatedChange(other.Id, f.Rates.Id, 6, Rand(2_000)).IsSuccess.ShouldBeTrue();
        f.Budget.StagePayersChange(other.Id, f.Rates.Id, 6, [new Payer(Anna, 100)], Members).IsSuccess.ShouldBeTrue();

        PlanPreview preview = f.Budget.Preview([f.Proposal.Id, other.Id], May2027).Value;
        RentalView view = RentalView.Of(2027, Flat, f.Budget.Lines, Actuals.None, May2027, preview: preview);

        preview.Proposals.ShouldAllBe(p => p.Conflict == null);
        view.Months[5].ExpensesPlanned.ShouldBe(600m);
    }

    // ---- commit

    [Test]
    public void CommittingGivesTheSharesThePreviewShowedForAPlanLineAndANewOne()
    {
        Fixture f = NewFixture();
        f.Budget.SetRentalShare(f.Rates.Id, Flat, 5, 60m, May2027, Units);
        LineId gym = StageNew(f, "Gym", LineDirection.Expense);
        Stage(f, gym, Cottage, 6, 50m);
        Stage(f, f.Rates.Id, Flat, 6, 30m);
        Stage(f, f.Rates.Id, Cottage, 6, 70m);
        PlanPreview preview = f.Budget.Preview([f.Proposal.Id], May2027).Value;
        decimal[] amounts = [.. f.Rates.PlannedAmounts.OrderBy(p => p.Month).Select(p => p.Amount.Amount)];
        f.Budget.ClearDomainEvents();

        f.Budget.CommitProposal(f.Proposal.Id, May2027).IsSuccess.ShouldBeTrue();

        foreach (PreviewedLine previewed in preview.Lines)
        {
            Line line = f.Budget.Lines.Single(l => l.Name == previewed.Name);
            foreach (RentalUnitId unit in new[] { Flat, Cottage })
            {
                Enumerable.Range(1, 12).Select(m => line.RentalShareFor(unit, m, new Dictionary<TriggerId, int>()))
                    .ShouldBe(PercentsOf(previewed, unit), previewed.Name);
            }
        }

        f.Rates.PlannedAmounts.OrderBy(p => p.Month).Select(p => p.Amount.Amount).ShouldBe(amounts);
        f.Budget.DomainEvents.OfType<LineRentalShareSetEvent>().Count().ShouldBe(3);
        f.Budget.Proposals.ShouldBeEmpty();
    }

    [Test]
    public void ACommitThatWouldPassAHundredPercentIsRefusedAndChangesNothing()
    {
        Fixture f = NewFixture();
        Stage(f, f.Rates.Id, Flat, 6, 60m);
        f.Budget.StageDatedChange(f.Proposal.Id, f.Rates.Id, 6, Rand(2_000));
        f.Budget.SetRentalShare(f.Rates.Id, Cottage, 5, 50m, May2027, Units).IsSuccess.ShouldBeTrue();

        f.Budget.CommitProposal(f.Proposal.Id, May2027).Error.ShouldBeOfType<InvalidRentalShareError>();

        f.Rates.RentalShares.ShouldHaveSingleItem().RentalUnitId.ShouldBe(Cottage);
        f.Rates.PlannedAmounts.ShouldAllBe(p => p.Amount == Rand(1_000));
        f.Budget.Proposals.ShouldContain(f.Proposal);
    }

    // ---- year copy

    [Test]
    public void YearCopyCarriesTheShareToNextYearsLine()
    {
        Fixture f = NewFixture();
        Stage(f, f.Rates.Id, Flat, 6, 30m);

        BudgetAggregate next = f.Budget.CopyToNextYear(null, May2027).Value;

        next.Proposals.ShouldHaveSingleItem().Changes.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            c => c.Kind.ShouldBe(ProposalChangeKind.RentalShareChange),
            c => c.LineId.ShouldBe(next.Lines.Single(l => l.Name == "Rates").Id),
            c => c.RentalUnitId.ShouldBe(Flat),
            c => c.Month.ShouldBe(6),
            c => c.Percent.ShouldBe(30m));
    }

    // ---- helpers

    private static Result<ProposalChange, BudgetError> Stage(Fixture f, LineId line, RentalUnitId unit, int month, decimal percent) =>
        f.Budget.StageRentalShare(f.Proposal.Id, line, unit, month, percent, May2027, Units);

    private static decimal[] PercentsOf(PreviewedLine line, RentalUnitId unit) =>
        [.. line.RentalShares.Select(m => m.Shares.FirstOrDefault(s => s.RentalUnitId == unit)?.Percent ?? 0m)];

    private static IReadOnlyList<ViewLine> MemberLines(Fixture f, PlanPreview? preview) =>
        BudgetView.Personal(f.Budget, Anna, MemberActuals.None, preview).Lines;

    private static Money Rand(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static LineId StageNew(Fixture f, string name, LineDirection direction) => f.Budget.StageNewLine(
        f.Proposal.Id,
        new NewLine(f.Home.Id, name, direction, LineType.Fixed, [new Payer(Anna, 100)], Beneficiary.Household),
        Members,
        Tags).Value.NewLineId!.Value;

    // Rates plans R1 000 all year, and Rent recovers R1 500 a month for the flat
    private static Fixture NewFixture()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        Line rates = budget.AddLine(
            new NewLine(home.Id, "Rates", LineDirection.Expense, LineType.Fixed, [new Payer(Anna, 100)], Beneficiary.Household),
            Members,
            Tags).Value;
        Line rent = budget.AddLine(
            new NewLine(home.Id, "Rent", LineDirection.Income, LineType.Fixed, [new Payer(Anna, 100)], Beneficiary.Household, RentalUnitId: Flat),
            Members,
            Tags,
            Units).Value;
        budget.Commit(1, [new LineAmount(rates.Id, Rand(1_000)), new LineAmount(rent.Id, Rand(1_500))], new DateOnly(2027, 1, 1));

        return new Fixture(budget, home, rates, rent, budget.CreateProposal("Let the flat").Value);
    }

    private sealed record Fixture(BudgetAggregate Budget, Category Home, Line Rates, Line Rent, Proposal Proposal);
}
