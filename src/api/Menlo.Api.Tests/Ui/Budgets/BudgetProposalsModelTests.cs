using Menlo.Api.Budget;
using Menlo.Api.Ui.Budgets;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;

namespace Menlo.Api.Tests.Ui.Budgets;

/// <summary>
/// What the side rail's Proposals section shows, and the forms in it, without a server.
/// </summary>
public sealed class BudgetProposalsModelTests
{
    private const string Empty = "No proposals yet.";

    private static ProposalDto Proposal(string name, int changes = 0) =>
        new(
            Guid.NewGuid(),
            name,
            [.. Enumerable.Range(0, changes).Select(_ => new ProposalChangeDto(
                Guid.NewGuid(), ProposalChangeKind.DatedChange, Guid.NewGuid(), 8, 100m, null, null, null))]);

    [Test]
    public void TheProposalsAreListedByNameWithoutRegardToCase()
    {
        ProposalDto[] proposals = [Proposal("School"), Proposal("beta"), Proposal("Alpha")];

        BudgetProposalsModel model = BudgetProposalsModel.For(2026, proposals, Empty);

        model.Items.Select(i => i.Name).ShouldBe(["Alpha", "beta", "School"]);
        model.Empty.ShouldBeNull();
    }

    [Test]
    public void AYearWithNoProposalsSaysSoButStillOffersTheForm()
    {
        BudgetProposalsModel model = BudgetProposalsModel.For(2026, [], Empty);

        model.Items.ShouldBeEmpty();
        model.Empty.ShouldBe(Empty);
        model.Add.Action.ShouldBe("/budgets/2026/proposals");
    }

    [Test]
    public void ARowCarriesItsAddressesAndLabels()
    {
        ProposalDto proposal = Proposal("New school");

        BudgetProposalItem item = BudgetProposalItem.For(2026, proposal);

        item.ShouldSatisfyAllConditions(
            i => i.Id.ShouldBe(proposal.Id),
            i => i.Name.ShouldBe("New school"),
            i => i.EditUrl.ShouldBe($"/budgets/2026/proposals/{proposal.Id}/edit"),
            i => i.DismissUrl.ShouldBe($"/budgets/2026/proposals/{proposal.Id}"),
            i => i.EditLabel.ShouldBe("Rename New school"),
            i => i.DismissLabel.ShouldBe("Dismiss New school"),
            i => i.DismissConfirm.ShouldContain("New school"));
    }

    [Test]
    [Arguments(0, "No changes yet")]
    [Arguments(1, "1 change")]
    [Arguments(2, "2 changes")]
    [Arguments(12, "12 changes")]
    public void ARowSaysHowManyChangesTheProposalHolds(int changes, string expected) =>
        BudgetProposalItem.For(2026, Proposal("New school", changes)).ChangeSummary.ShouldBe(expected);

    [Test]
    public void AProposalWithoutAChangeListHoldsNoChanges() =>
        BudgetProposalItem.For(2026, new ProposalDto(Guid.NewGuid(), "New school")).ChangeSummary.ShouldBe("No changes yet");

    [Test]
    public void TheAddFormKeepsWhatWasTyped()
    {
        BudgetProposalAddFormModel empty = BudgetProposalAddFormModel.For(2026);
        BudgetProposalAddFormModel typed = BudgetProposalAddFormModel.For(2026, "New school");

        empty.Name.ShouldBeEmpty();
        empty.Errors.IsValid.ShouldBeTrue();
        typed.Name.ShouldBe("New school");
    }

    [Test]
    public void TheEditFormStartsWithTheProposalsNameAndKeepsWhatWasTyped()
    {
        ProposalDto proposal = Proposal("New school");

        BudgetProposalEditFormModel own = BudgetProposalEditFormModel.For(2026, proposal);
        BudgetProposalEditFormModel typed = BudgetProposalEditFormModel.For(2026, proposal, "");

        own.ShouldSatisfyAllConditions(
            f => f.Name.ShouldBe("New school"),
            f => f.Action.ShouldBe($"/budgets/2026/proposals/{proposal.Id}"),
            f => f.CancelUrl.ShouldBe($"/budgets/2026/proposals/{proposal.Id}"));
        typed.Name.ShouldBeEmpty();
    }

    [Test]
    public void OnlyTheOpenProposalsSectionGetsTheProposals()
    {
        BudgetQuery query = new(2026, BudgetRailSection.ProposalsKey);

        BudgetPageModel page = BudgetPageModel.Create(
            query, true, new DateOnly(2026, 7, 1), proposals: [Proposal("New school")]);

        page.Rail.Single(i => i.Section.Key == BudgetRailSection.ProposalsKey).Proposals!.Items.Single().Name.ShouldBe("New school");
        page.Rail.Where(i => i.Section.Key != BudgetRailSection.ProposalsKey).ShouldAllBe(i => i.Proposals == null);
    }

    [Test]
    public void TheAgentHeaderIsLeftOutUntilItsStatusIsLoaded() =>
        BudgetProposalsModel.For(2026, [], Empty).Agent.ShouldBeNull();

    [Test]
    public void TheAgentHeaderPostsToTheRunsAddressAndNoticesAnOfflineModel()
    {
        BudgetAgentModel online = BudgetProposalsModel.For(2026, [], Empty, agent: new AgentStatusDto(false, null, true, 0, [])).Agent!;
        BudgetAgentModel offline = BudgetProposalsModel.For(2026, [], Empty, agent: new AgentStatusDto(false, null, false, 0, [])).Agent!;

        online.ShouldSatisfyAllConditions(
            a => a.CheckUrl.ShouldBe("/budgets/2026/agent/runs"),
            a => a.Offline.ShouldBeNull(),
            a => a.LastRun.ShouldBeNull(),
            a => a.Running.ShouldBeFalse());
        offline.Offline.ShouldBe(BudgetAgentModel.OfflineNotice);
    }

    [Test]
    public void TheAgentHeaderSaysHowManyProblemsAreQueuedWhetherTheModelIsOfflineOrDidNotFinish()
    {
        IReadOnlyList<QueuedProblemDto> one = [new("Household", 6, ModelPassFailure.Unavailable)];
        IReadOnlyList<QueuedProblemDto> two = [.. one, new("Ann", 7, ModelPassFailure.Unavailable)];

        BudgetAgentModel offlineOne = BudgetAgentModel.For(2026, new AgentStatusDto(false, null, false, 0, one));
        BudgetAgentModel offlineTwo = BudgetAgentModel.For(2026, new AgentStatusDto(false, null, false, 0, two));
        BudgetAgentModel timedOut = BudgetAgentModel.For(2026, new AgentStatusDto(false, null, true, 0, two));

        offlineOne.Offline.ShouldBe($"{BudgetAgentModel.OfflineNotice} 1 problem is waiting for it and will be picked up by the next check.");
        offlineTwo.Offline.ShouldBe($"{BudgetAgentModel.OfflineNotice} 2 problems are waiting for it and will be picked up by the next check.");
        timedOut.Offline.ShouldBe("The agent's model didn't finish its last check. 2 problems are waiting for it and will be picked up by the next check.");
    }

    [Test]
    [Arguments(AgentRunOutcome.Running, 0, 0, "Checking the budget now.")]
    [Arguments(AgentRunOutcome.Completed, 0, 0, "Last check found nothing new to suggest.")]
    [Arguments(AgentRunOutcome.Completed, 1, 0, "Last check made 1 suggestion.")]
    [Arguments(AgentRunOutcome.Completed, 2, 3, "Last check made 5 suggestions.")]
    [Arguments(AgentRunOutcome.TimedOut, 0, 0, "Last check took too long and was stopped.")]
    [Arguments(AgentRunOutcome.Failed, 0, 0, "Last check failed.")]
    public void TheAgentHeaderSaysWhatTheLastRunDid(AgentRunOutcome outcome, int created, int replaced, string expected)
    {
        DateTimeOffset at = new(2026, 7, 15, 2, 0, 0, TimeSpan.Zero);
        AgentRunDto run = new(2026, at, outcome == AgentRunOutcome.Running ? null : at, outcome, created, replaced);

        BudgetAgentModel model = BudgetAgentModel.For(2026, new AgentStatusDto(outcome == AgentRunOutcome.Running, run, true, 0, []));

        model.LastRun.ShouldBe(expected);
        model.Running.ShouldBe(outcome == AgentRunOutcome.Running);
    }

    // ---- Switching on ----

    private static ProposalConflictDto Conflict(params int[] months) =>
        new(Guid.NewGuid(), "Raise rates", Guid.NewGuid(), "Rates", months);

    [Test]
    public void AProposalBlockedByALoopNamesTheLineThatWouldFollowItself()
    {
        BudgetProposalItem.BlockedText(2026, Conflict(7, 8) with { Loop = true })
            .ShouldBe("Blocked: with Raise rates, Rates would follow itself. Switch Raise rates off to preview it.");
        BudgetProposalItem.BlockedText(2026, Conflict(7, 8) with { Loop = true, ProposalId = null, ProposalName = null })
            .ShouldBe("Blocked: Rates would follow itself. Take its percentage out, or change what it follows.");
    }

    [Test]
    public void AProposalBlockedByATriggerNamesTheTrigger() =>
        BudgetProposalItem.BlockedText(2026, new ProposalConflictDto(Guid.NewGuid(), "Raise rates", null, null, [], TriggerId: Guid.NewGuid(), TriggerName: "New job"))
            .ShouldBe("Blocked: it changes the trigger New job, as Raise rates does. Switch Raise rates off to preview it.");

    [Test]
    public void ATriggersChangesAreListedFromWhatThePlanHas()
    {
        Guid job = Guid.NewGuid();
        PlanDto plan = new(2026, [], Triggers: [new(new TriggerDto(job, "Best job", 10, TriggerState.Expected), null, "New job", 6)]);
        static ProposalChangeDto Change(ProposalChangeKind kind, Guid? trigger, int? month, string? name) =>
            new(Guid.NewGuid(), kind, null, month, null, null, trigger, null, Name: name);
        ProposalChangeDto[] changes =
        [
            Change(ProposalChangeKind.NewTrigger, Guid.NewGuid(), 6, "Bonus"),
            Change(ProposalChangeKind.TriggerChange, job, 8, null),
            Change(ProposalChangeKind.TriggerChange, job, null, "Better job"),
            Change(ProposalChangeKind.TriggerChange, job, 8, "Better job"),
            Change(ProposalChangeKind.TriggerChange, Guid.NewGuid(), 8, null)
        ];

        BudgetProposalItem.For(2026, new ProposalDto(Guid.NewGuid(), "New school", changes), plan: plan)
            .Changes!.Select(c => c.Text).ShouldBe(
            [
                "New trigger Bonus in June",
                "New job: moves from June to August",
                "New job: renamed to Better job",
                "New job: moves from June to August, renamed to Better job",
                "A trigger: moves to August"
            ]);
    }

    [Test]
    public void AChangeThatFollowsATriggerNamesWhoPaysTheRentalUnitAndTheTrigger()
    {
        (Guid bond, Guid job, Guid let) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        MemberDto[] members = [new(Guid.NewGuid(), "Sam"), new(Guid.NewGuid(), "Alex")];
        RentalUnitDto cottage = new(Guid.NewGuid(), "Cottage");
        PlanDto plan = new(
            2026,
            [new PlanCategoryDto(Guid.NewGuid(), "Home", null, true, [new PlanLineDto(bond, "Bond", LineDirection.Expense, [], 0m)])],
            Triggers: [new PreviewTriggerDto(new TriggerDto(let, "Moved and renamed", 9, TriggerState.Expected), null, "Cottage let", 8)]);
        ProposalDto proposal = new(
            Guid.NewGuid(),
            "New job",
            [
                new(Guid.NewGuid(), ProposalChangeKind.NewTrigger, null, 6, null, null, job, null, Name: "New job"),
                new(Guid.NewGuid(), ProposalChangeKind.TriggeredPayers, bond, null, null, null, job, null, [new PayerDto(members[0].Id, 60), new PayerDto(members[1].Id, 40)]),
                new(Guid.NewGuid(), ProposalChangeKind.TriggeredRentalShare, bond, null, null, 30m, let, null, RentalUnitId: cottage.Id)
            ]);

        BudgetProposalItem.For(2026, proposal, plan: plan, rentalUnits: [cottage], members: members).Changes!.Select(c => c.Text).ShouldBe(
        [
            "New trigger New job in June",
            "Bond: Sam 60%, Alex 40% once New job happens",
            "Bond: 30% to Cottage once Cottage let happens"
        ]);
    }

    [Test]
    public void ARemovalIsListedAsTheChangeThePlanHas()
    {
        Guid rent = Guid.NewGuid();
        Guid change = Guid.NewGuid();
        StoredChangesDto stored = new(
            new Dictionary<int, decimal> { [9] = 4000m },
            new Dictionary<int, decimal> { [3] = 900m },
            [new YearlyChangeDto(change, rent, 7, 7m, null, [])],
            [new SeasonalVariationDto(change, rent, [6, 7], null, -200m, [])],
            [new ConditionalChangeDto(change, rent, Guid.NewGuid(), null, 150m, [])],
            [new TriggeredPayersDto(change, rent, Guid.NewGuid(), [new PayerDto(Guid.NewGuid(), 100)])],
            [new TriggeredRentalShareDto(change, rent, Guid.NewGuid(), Guid.NewGuid(), 40m)]);
        PlanDto plan = new(2026, [new PlanCategoryDto(Guid.NewGuid(), "Home", null, true,
            [new PlanLineDto(rent, "Rent", LineDirection.Expense, [.. Enumerable.Repeat(0m, 12)], 0m, Stored: stored)])]);
        RemovedChangeDto[] removed =
        [
            new(ProposalChangeKind.Override, 9),
            new(ProposalChangeKind.EventAmount, 3),
            new(ProposalChangeKind.YearlyChange, Id: change),
            new(ProposalChangeKind.SeasonalVariation, Id: change),
            new(ProposalChangeKind.ConditionalChange, Id: change),
            new(ProposalChangeKind.TriggeredPayers, Id: change),
            new(ProposalChangeKind.TriggeredRentalShare, Id: change)
        ];
        ProposalDto proposal = new(
            Guid.NewGuid(),
            "Cheaper",
            [.. removed.Select(r => new ProposalChangeDto(Guid.NewGuid(), ProposalChangeKind.Removal, rent, null, null, null, null, null, Removes: r))]);

        Texts(plan).ShouldBe(
        [
            "Rent: removes R 4 000.00 in September only",
            "Rent: removes R 900.00 in March",
            "Rent: removes +7% every year from July",
            "Rent: removes \u2212R 200.00 in June and July every year",
            "Rent: removes +R 150.00 from its trigger",
            "Rent: removes a member 100% once its trigger happens",
            "Rent: removes 40% to a rental unit once its trigger happens"
        ]);
        Texts(null).ShouldBe(
        [
            "A line: removes the amount in September only",
            "A line: removes the amount in March",
            "A line: removes a yearly change",
            "A line: removes a seasonal variation",
            "A line: removes a change that follows a trigger",
            "A line: removes a who-pays change that follows a trigger",
            "A line: removes a rental share that follows a trigger"
        ]);

        string[] Texts(PlanDto? from) =>
            [.. BudgetProposalItem.For(2026, proposal, plan: from).Changes!.Select(c => c.Text.Replace('\u00A0', ' ').Replace('\u202F', ' '))];
    }

    [Test]
    public void AProposalOffersToBeSwitchedOnUntilItIs()
    {
        ProposalDto proposal = Proposal("New school");

        BudgetProposalItem off = BudgetProposalsModel.For(2026, [proposal], Empty).Items.Single();
        BudgetProposalItem on = BudgetProposalsModel.For(2026, [proposal], Empty, switchedOn: [proposal.Id]).Items.Single();

        off.ShouldSatisfyAllConditions(
            i => i.IsOn.ShouldBeFalse(),
            i => i.On.ShouldBe("false"),
            i => i.SwitchUrl.ShouldBe($"/budgets/2026/proposals/{proposal.Id}/on"),
            i => i.SwitchLabel.ShouldBe("Switch on New school"),
            i => i.Blocked.ShouldBeNull());
        on.ShouldSatisfyAllConditions(
            i => i.IsOn.ShouldBeTrue(),
            i => i.On.ShouldBe("true"),
            i => i.SwitchLabel.ShouldBe("Switch off New school"));
    }

    [Test]
    public void AProposalThePreviewBlocksSaysWhy()
    {
        ProposalDto proposal = Proposal("Lower rates");
        PreviewProposalDto[] previewed = [new(proposal.Id, proposal.Name, true, Conflict(11, 12))];

        BudgetProposalItem item = BudgetProposalsModel.For(2026, [proposal], Empty, switchedOn: [proposal.Id], previewed: previewed).Items.Single();

        item.Blocked.ShouldBe("Blocked: it changes Rates in November to December, as Raise rates does. Switch Raise rates off to preview it.");
    }

    [Test]
    public void AProposalThePreviewAppliesIsNotBlocked()
    {
        ProposalDto proposal = Proposal("Raise rates");
        PreviewProposalDto[] previewed = [new(proposal.Id, proposal.Name, false, null)];

        BudgetProposalsModel.For(2026, [proposal], Empty, switchedOn: [proposal.Id], previewed: previewed)
            .Items.Single().Blocked.ShouldBeNull();
    }

    [Test]
    [Arguments(new[] { 9 }, "September")]
    [Arguments(new[] { 9, 10, 11 }, "September to November")]
    [Arguments(new[] { 12, 9, 10 }, "September, October, December")]
    [Arguments(new[] { 8, 11 }, "August, November")]
    [Arguments(new int[0], "the same months")]
    public void TheBlockedReasonNamesTheMonthsTheyClashIn(int[] months, string expected) =>
        BudgetProposalItem.BlockedText(2026, Conflict(months)).ShouldContain($"in {expected},");

    [Test]
    public void TheBannerNamesTheProposalsPreviewedAndWhyAnyIsBlocked()
    {
        Guid raise = Guid.NewGuid();
        Guid lower = Guid.NewGuid();
        PreviewProposalDto[] previewed =
        [
            new(raise, "Raise rates", false, null),
            new(lower, "Lower rates", true, Conflict(11, 12))
        ];

        BudgetPreviewBannerModel banner = BudgetPreviewBannerModel.For(2026, previewed, [raise, lower])!;

        banner.ShouldSatisfyAllConditions(
            b => b.Title.ShouldBe("Previewing Raise rates"),
            b => b.SwitchOffUrl.ShouldBe("/budgets/2026/proposals/on"),
            b => b.SwitchOffLabel.ShouldBe("Switch all off"),
            b => b.Blocked.ShouldHaveSingleItem().Name.ShouldBe("Lower rates"));
        banner.Blocked[0].Reason.ShouldStartWith("Blocked: it changes Rates in November to December");
    }

    [Test]
    public void TheBannerSaysNothingIsPreviewedWhenEveryProposalOnIsBlocked()
    {
        Guid lower = Guid.NewGuid();
        PreviewProposalDto[] previewed = [new(lower, "Lower rates", true, Conflict(11))];

        BudgetPreviewBannerModel banner = BudgetPreviewBannerModel.For(2026, previewed, [lower])!;

        banner.Title.ShouldBe("Nothing previewed");
        banner.SwitchOffLabel.ShouldBe("Switch off");
    }

    [Test]
    public void ThereIsNoBannerWhenNothingIsSwitchedOnOrThereIsNoPreview()
    {
        Guid working = Guid.NewGuid();
        PreviewProposalDto[] previewed = [new(working, "New school", false, null)];

        BudgetPreviewBannerModel.For(2026, previewed, []).ShouldBeNull();
        BudgetPreviewBannerModel.For(2026, null, [working]).ShouldBeNull();
    }

    [Test]
    public void AProposalWithChangesOffersCommitAndATakeOutPerChange()
    {
        ProposalDto proposal = Proposal("New school", 2);

        BudgetProposalItem item = BudgetProposalItem.For(2026, proposal);

        item.HasChanges.ShouldBeTrue();
        item.CommitUrl.ShouldBe($"/budgets/2026/proposals/{proposal.Id}/commit");
        item.CommitLabel.ShouldBe("Commit New school");
        item.CommitConfirm.ShouldContain("New school");
        item.Changes!.Select(c => c.TakeOutUrl).ShouldBe(
            [.. proposal.Changes!.Select(c => $"/budgets/2026/proposals/{proposal.Id}/changes/{c.Id}")]);
    }

    [Test]
    public void AProposalWithNoChangesHasNothingToCommit()
    {
        BudgetProposalItem.For(2026, Proposal("New school")).HasChanges.ShouldBeFalse();
    }

    [Test]
    public void EachKindOfChangeIsDescribedByItsLineAndWhenItApplies()
    {
        Guid rates = Guid.NewGuid();
        PlanDto plan = new(
            2026,
            [new PlanCategoryDto(Guid.NewGuid(), "Home", null, true, [new PlanLineDto(rates, "Rates", LineDirection.Expense, [], 0m)])]);
        ProposedLineDto gym = new(Guid.NewGuid(), "Gym", LineDirection.Expense, LineType.Fixed, [], new BeneficiaryDto(Household: true), false);
        RentalUnitDto cottage = new(Guid.NewGuid(), "Cottage");
        ProposalChangeDto[] changes =
        [
            new(Guid.NewGuid(), ProposalChangeKind.DatedChange, rates, 6, 1500m, null, null, null),
            new(Guid.NewGuid(), ProposalChangeKind.EventAmount, rates, 10, 2400m, null, null, null),
            new(Guid.NewGuid(), ProposalChangeKind.ConditionalChange, rates, null, null, 10m, Guid.NewGuid(), null),
            new(Guid.NewGuid(), ProposalChangeKind.ConditionalChange, rates, null, -200m, null, Guid.NewGuid(), null),
            new(Guid.NewGuid(), ProposalChangeKind.ConditionalChange, rates, null, null, null, Guid.NewGuid(), null),
            new(Guid.NewGuid(), ProposalChangeKind.DatedChange, Guid.NewGuid(), 0, null, null, null, null),
            new(Guid.NewGuid(), ProposalChangeKind.NewLine, Guid.NewGuid(), null, null, null, null, gym),
            new(Guid.NewGuid(), ProposalChangeKind.PayersChange, rates, 8, null, null, null, null, [new PayerDto(Guid.NewGuid(), 100)]),
            new(Guid.NewGuid(), ProposalChangeKind.Override, rates, 3, 9000m, null, null, null),
            new(Guid.NewGuid(), ProposalChangeKind.YearlyChange, rates, 7, null, 7m, null, null),
            new(Guid.NewGuid(), ProposalChangeKind.SeasonalVariation, rates, null, 400m, null, null, null, null, [6, 7, 8]),
            new(Guid.NewGuid(), ProposalChangeKind.RentalShareChange, rates, 6, null, 30m, null, null, RentalUnitId: cottage.Id),
            new(Guid.NewGuid(), ProposalChangeKind.RentalShareChange, rates, 6, null, 12.5m, null, null, RentalUnitId: Guid.NewGuid()),
            new(Guid.NewGuid(), ProposalChangeKind.PercentageChange, rates, null, null, null, null, null, Percentage: new PercentageDto(32.8002m, null, Guid.NewGuid(), "Main job gross")),
            new(Guid.NewGuid(), ProposalChangeKind.PercentageChange, rates, null, null, null, null, null)
        ];

        BudgetProposalItem item = BudgetProposalItem.For(2026, new ProposalDto(Guid.NewGuid(), "New school", changes), plan: plan, rentalUnits: [cottage]);
        string[] texts = [.. item.Changes!.Select(c => c.Text.Replace('\u00A0', ' ').Replace('\u202F', ' '))];

        texts.ShouldBe(
        [
            "Rates: R 1 500.00 from June",
            "Rates: R 2 400.00 in October",
            "Rates: +10% from its trigger",
            "Rates: −R 200.00 from its trigger",
            "Rates: a change from its trigger",
            "A line: no amount from the start of the year",
            "New line Gym",
            "Rates: who pays changes from August",
            "Rates: R 9 000.00 in March only",
            "Rates: +7% every year from July",
            "Rates: +R 400.00 in June, July and August every year",
            "Rates: 30% to Cottage from June",
            "Rates: 12.5% to a rental unit from June",
            "Rates: 32.8002% of Main job gross",
            "Rates: no longer a percentage"
        ]);
        item.Changes![0].TakeOutLabel.ShouldStartWith("Take out Rates");
        item.Changes[0].TakeOutLabel.ShouldEndWith("from New school");
    }

    [Test]
    [Arguments(SuggestionTrigger.VariableOverTrend, "Running over its trend")]
    [Arguments(SuggestionTrigger.VariableUnderTrend, "Running under its trend")]
    [Arguments(SuggestionTrigger.ProvisionOver, "Provision going over")]
    [Arguments(SuggestionTrigger.FixedAmountChanged, "Paid at a new amount")]
    [Arguments(SuggestionTrigger.EventMissed, "Nothing recorded for the event")]
    public void AnAgentProposalCarriesItsMarkerTriggerAndReason(SuggestionTrigger trigger, string expected)
    {
        ProposalDto proposal = new(
            Guid.NewGuid(), "Plan for what Water costs", null,
            new SuggestionDto(trigger, Guid.NewGuid(), VarianceBand.Worse, "Water was R640 against R500 planned.", false));

        BudgetProposalItem item = BudgetProposalItem.For(2026, proposal);

        item.FromAgent.ShouldBe("true");
        item.Suggestion.ShouldNotBeNull().ShouldBe(new BudgetSuggestionItem("Suggested by the agent", expected, "Water was R640 against R500 planned."));
    }

    [Test]
    public void AMembersProposalHasNoMarker()
    {
        BudgetProposalItem item = BudgetProposalItem.For(2026, Proposal("New school"));

        item.FromAgent.ShouldBe("false");
        item.Suggestion.ShouldBeNull();
    }
}
