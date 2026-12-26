using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Ui;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using System.Text.Json;

namespace Menlo.Api.Tests.Mcp;

/// <summary>
/// The tools for proposals. None of them changes what the budget plans: a member commits or dismisses a proposal in the app.
/// </summary>
public sealed partial class McpBudgetToolTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static DateTimeOffset InMay(int year) => new(year, 5, 10, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task GivenABudget_WhenMakingAndRenamingProposals()
    {
        await using Session session = await Session.StartAsync(fixture, InMay);

        ToolResult made = await session.CallListAsync("add_proposals", new object[] { new { name = " Holiday in March " }, new { name = " " }, new { name = "School" } });
        Guid holiday = made.Items[0].GetProperty("id").GetGuid();
        ToolResult renamed = await session.CallAsync(
            "rename_proposals",
            new
            {
                year = session.Year,
                version = made.Json.GetProperty("version").GetString(),
                items = new object[] { new { proposalId = holiday, name = "Holiday in April" }, new { proposalId = Guid.NewGuid(), name = "Nothing" } }
            });
        ToolResult listed = await session.CallAsync("list_proposals", new { year = session.Year });

        ItShouldSaveTheGoodOnesAndSayWhyTheOtherWasRefused();
        ItShouldRenameTheOneItNames();
        ItShouldListThemByNameWithTheVersion();

        void ItShouldSaveTheGoodOnesAndSayWhyTheOtherWasRefused()
        {
            Counts(made).ShouldBe((2, 1));
            made.Items[0].GetProperty("name").GetString().ShouldBe("Holiday in March");
            made.Items[1].GetProperty("code").GetString().ShouldBe("Budget.InvalidProposalName");
        }

        void ItShouldRenameTheOneItNames()
        {
            Counts(renamed).ShouldBe((1, 1));
            renamed.Items[1].GetProperty("code").GetString().ShouldBe("Budget.ProposalNotFound");
            renamed.Items[1].GetProperty("reason").GetString()!.ShouldContain("list_proposals");
        }

        void ItShouldListThemByNameWithTheVersion()
        {
            listed.Json.GetProperty("version").GetString().ShouldBe(renamed.Json.GetProperty("version").GetString());
            JsonElement[] proposals = [.. listed.Json.GetProperty("proposals").EnumerateArray()];
            proposals.Select(p => p.GetProperty("name").GetString()).ShouldBe(["Holiday in April", "School"]);
            proposals[0].GetProperty("id").GetGuid().ShouldBe(holiday);
            proposals.ShouldAllBe(p => p.GetProperty("changes").GetArrayLength() == 0);
        }
    }

    [Test]
    public async Task GivenASuggestionFromTheAgent_WhenListingProposals()
    {
        await using Session session = await Session.StartAsync(fixture, InMay);
        (_, Guid rent, _) = await session.AddTwoLinesAsync();
        Result<SuggestionResultDto, BudgetError> suggested = await session.AskAsync((BudgetProposalHandlers proposals) => proposals.SuggestAsync(
            session.Year,
            new SuggestRequest(rent, Menlo.Lib.Budget.Entities.SuggestionTrigger.FixedAmountChanged, Menlo.Lib.Budget.VarianceBand.Worse, "Follow Rent", "Rent went up to R5 200."),
            Cancellation));
        suggested.IsSuccess.ShouldBeTrue();

        ToolResult listed = await session.CallAsync("list_proposals", new { year = session.Year });

        JsonElement suggestion = listed.Json.GetProperty("proposals").EnumerateArray().Single().GetProperty("suggestion");
        suggestion.GetProperty("reason").GetString().ShouldBe("Rent went up to R5 200.");
        suggestion.GetProperty("lineId").GetGuid().ShouldBe(rent);
        suggestion.GetProperty("trigger").GetString().ShouldBe("FixedAmountChanged");
        suggestion.GetProperty("workedOn").GetBoolean().ShouldBeFalse();
    }

    [Test]
    public async Task GivenAYearWithoutABudget_WhenListingOrPreviewingProposals()
    {
        await using Session session = await Session.StartAsync(fixture, InMay);

        ToolResult listed = await session.CallAsync("list_proposals", new { year = 1999 });
        ToolResult previewed = await session.CallAsync("preview_proposals", new { year = 1999, proposalIds = new[] { Guid.NewGuid() } });
        ToolResult none = await session.CallAsync("preview_proposals", new { year = session.Year, proposalIds = Array.Empty<Guid>() });
        ToolResult unknown = await session.CallAsync("preview_proposals", new { year = session.Year, proposalIds = new[] { Guid.NewGuid() } });

        new[] { listed, previewed, none, unknown }.ShouldAllBe(r => r.IsError);
        listed.Text.ShouldContain("Budget.NotFound");
        previewed.Text.ShouldContain("Budget.NotFound");
        none.Text.ShouldContain("at least one proposal");
        unknown.Text.ShouldContain("Budget.ProposalNotFound");
    }

    [Test]
    public async Task GivenAProposal_WhenStagingEveryKindOfChange()
    {
        await using Session session = await Session.StartAsync(fixture, InMay);
        Household home = await SetUpHouseholdAsync(session);
        JsonElement before = await ReadBudgetAsync(session);

        foreach (ProposalChangeKind kind in Enum.GetValues<ProposalChangeKind>())
        {
            Guid proposal = await AddProposalAsync(session, kind.ToString());
            ToolResult staged = await session.CallListAsync("add_proposal_changes", new[] { ItemFor(home, proposal, kind) });

            Counts(staged).ShouldBe((1, 0), $"{kind}: {staged.Text}");
            ProposalChangeDto change = (await ListedAsync(session, proposal)).Changes!.ShouldHaveSingleItem();
            change.Kind.ShouldBe(kind);
            change.Id.ShouldBe(staged.Items[0].GetProperty("id").GetGuid());
        }

        ItShouldLeaveTheBudgetAsItWas(before, await ReadBudgetAsync(session));
    }

    [Test]
    public async Task GivenANewLineAndTrigger_WhenLaterChangesNameThemAndTheyAreTakenOut()
    {
        await using Session session = await Session.StartAsync(fixture, InMay);
        Household home = await SetUpHouseholdAsync(session);
        Guid proposal = await AddProposalAsync(session, "New school");
        JsonElement before = await ReadBudgetAsync(session);

        ToolResult first = await session.CallListAsync(
            "add_proposal_changes", new[] { ItemFor(home, proposal, ProposalChangeKind.NewLine), ItemFor(home, proposal, ProposalChangeKind.NewTrigger) });
        Guid line = first.Items[0].GetProperty("id").GetGuid();
        Guid trigger = first.Items[1].GetProperty("id").GetGuid();
        ToolResult second = await session.CallListAsync(
            "add_proposal_changes",
            new object[]
            {
                new { proposalId = proposal, kind = "datedChange", lineId = line, month = 6, amount = "450.00" },
                new { proposalId = proposal, kind = "conditionalChange", lineId = home.Rent, triggerId = trigger, percent = 10 },
                new { proposalId = proposal, kind = "datedChange", lineId = home.Rent, month = 6, amount = "5200.00" },
                new { proposalId = proposal, kind = "datedChange", lineId = Guid.NewGuid(), month = 6, amount = "1.00" }
            });
        Guid[] staged = [.. second.Items.Take(3).Select(i => i.GetProperty("id").GetGuid())];
        ToolResult removed = await session.CallListAsync(
            "remove_proposal_changes",
            new[]
            {
                new { proposalId = proposal, changeId = line },
                new { proposalId = proposal, changeId = line },
                new { proposalId = proposal, changeId = trigger }
            });

        ItShouldStageTheChangesThatFollowThem();
        ItShouldNameWhatWentWithEach();
        (await ListedAsync(session, proposal)).Changes!.ShouldHaveSingleItem().Id.ShouldBe(staged[2]);
        ItShouldLeaveTheBudgetAsItWas(before, await ReadBudgetAsync(session));

        void ItShouldStageTheChangesThatFollowThem()
        {
            first.Items[0].GetProperty("name").GetString().ShouldBe("Lessons");
            first.Items[1].GetProperty("name").GetString().ShouldBe("New job");
            Counts(second).ShouldBe((3, 1), second.Text);
            second.Items[3].GetProperty("code").GetString().ShouldBe("Budget.LineNotFound");
            second.Items[3].GetProperty("reason").GetString()!.ShouldContain("id of a newLine in the same proposal");
        }

        void ItShouldNameWhatWentWithEach()
        {
            Counts(removed).ShouldBe((2, 1), removed.Text);
            JsonElement withLine = removed.Items[0].GetProperty("alsoRemoved").EnumerateArray().Single();
            (withLine.GetProperty("id").GetGuid(), withLine.GetProperty("kind").GetString()).ShouldBe((staged[0], "DatedChange"));
            removed.Items[1].GetProperty("code").GetString().ShouldBe("Budget.ProposalChangeNotFound");
            removed.Items[2].GetProperty("alsoRemoved").EnumerateArray().Single().GetProperty("id").GetGuid().ShouldBe(staged[1]);
        }
    }

    [Test]
    public async Task GivenStagedChanges_WhenEditingThemAndTakingOneOut()
    {
        await using Session session = await Session.StartAsync(fixture, InMay);
        Household home = await SetUpHouseholdAsync(session);
        Guid other = await session.AddMemberAsync("Ben");
        Guid proposal = await AddProposalAsync(session, "Try it");
        ToolResult staged = await session.CallListAsync(
            "add_proposal_changes",
            new[]
            {
                ItemFor(home, proposal, ProposalChangeKind.DatedChange),
                ItemFor(home, proposal, ProposalChangeKind.PayersChange),
                ItemFor(home, proposal, ProposalChangeKind.NewLine),
                ItemFor(home, proposal, ProposalChangeKind.Removal),
                ItemFor(home, proposal, ProposalChangeKind.PercentageChange)
            });
        Guid[] ids = [.. staged.Items.Select(i => i.GetProperty("id").GetGuid())];
        JsonElement before = await ReadBudgetAsync(session);

        ToolResult edited = await session.CallListAsync(
            "change_proposal_changes",
            new object[]
            {
                new { proposalId = proposal, changeId = ids[0], month = 8, amount = "5300.50" },
                new { proposalId = proposal, changeId = ids[1], payers = Payers(other, 100) },
                new { proposalId = proposal, changeId = ids[2], line = new { name = "Music" } },
                new { proposalId = proposal, changeId = ids[3], month = 10 },
                new { proposalId = proposal, changeId = ids[0], amount = "a lot" },
                new { proposalId = proposal, changeId = ids[0], amount = "12345678901234567890.00" },
                new { proposalId = proposal, changeId = ids[4], percentage = (object?)null }
            });
        ToolResult removed = await session.CallListAsync("remove_proposal_changes", new[] { new { proposalId = proposal, changeId = ids[3] } });
        IReadOnlyList<ProposalChangeDto> changes = (await ListedAsync(session, proposal)).Changes!;

        Counts(edited).ShouldBe((4, 3), edited.Text);
        edited.Items.Select(i => i.GetProperty("status").GetString()).ShouldBe(["ok", "ok", "ok", "refused", "refused", "refused", "ok"]);
        edited.Items[2].GetProperty("name").GetString().ShouldBe("Music");
        edited.Items[4].GetProperty("reason").GetString()!.ShouldContain("isn't an amount");
        edited.Items[5].GetProperty("reason").GetString()!.ShouldContain("too large");
        removed.Items[0].TryGetProperty("alsoRemoved", out _).ShouldBeFalse();
        changes.Select(c => c.Id).ShouldBe([ids[0], ids[1], ids[2], ids[4]]);
        (changes[0].Month, changes[0].Amount).ShouldBe((8, 5300.50m));
        changes[1].Payers.ShouldBe([new PayerDto(other, 100)]);
        changes[2].Line!.Name.ShouldBe("Music");
        changes[3].Percentage.ShouldBeNull();
        ItShouldLeaveTheBudgetAsItWas(before, await ReadBudgetAsync(session));
    }

    [Test]
    public async Task GivenAStaleVersion_WhenChangingProposals()
    {
        await using Session session = await Session.StartAsync(fixture, InMay);
        Household home = await SetUpHouseholdAsync(session);
        Guid proposal = await AddProposalAsync(session, "Try it");
        ToolResult staged = await session.CallListAsync("add_proposal_changes", new[] { ItemFor(home, proposal, ProposalChangeKind.DatedChange) });
        Guid change = staged.Items[0].GetProperty("id").GetGuid();
        string stale = staged.Json.GetProperty("version").GetString()!;
        await session.CallListAsync("rename_proposals", new[] { new { proposalId = proposal, name = "Renamed since" } });
        string before = JsonSerializer.Serialize(await AllProposalsAsync(session), Web);

        (string Tool, object Item)[] calls =
        [
            ("add_proposals", new { name = "Another" }),
            ("rename_proposals", new { proposalId = proposal, name = "Mine" }),
            ("add_proposal_changes", ItemFor(home, proposal, ProposalChangeKind.NewTrigger)),
            ("change_proposal_changes", new { proposalId = proposal, changeId = change, month = 9 }),
            ("remove_proposal_changes", new { proposalId = proposal, changeId = change })
        ];
        foreach ((string tool, object item) in calls)
        {
            ToolResult refused = await session.CallAsync(tool, new { year = session.Year, version = stale, items = new[] { item } });
            refused.IsError.ShouldBeTrue(tool);
            refused.Text.ShouldContain("Budget.Changed", customMessage: tool);
        }

        JsonSerializer.Serialize(await AllProposalsAsync(session), Web).ShouldBe(before);
    }

    [Test]
    public async Task GivenProposalsThatClash_WhenPreviewingThem()
    {
        await using Session session = await Session.StartAsync(fixture, InMay);
        Household home = await SetUpHouseholdAsync(session);
        Guid other = await session.AddMemberAsync("Ben");
        Guid first = await AddProposalAsync(session, "Dearer rent");
        Guid clash = await AddProposalAsync(session, "Cheaper rent");
        Guid lessons = await AddProposalAsync(session, "Lessons");
        await StageAllAsync(session,
            ItemFor(home, first, ProposalChangeKind.DatedChange),
            new { proposalId = first, kind = "payersChange", lineId = home.Water, month = 7, payers = Payers(other, 100) },
            new { proposalId = first, kind = "rentalShareChange", lineId = home.Rent, month = 7, rentalUnitId = home.Unit, percent = 25 },
            new { proposalId = clash, kind = "datedChange", lineId = home.Rent, month = 7, amount = "100.00" });
        ToolResult line = await session.CallListAsync("add_proposal_changes", new[] { ItemFor(home, lessons, ProposalChangeKind.NewLine) });
        Guid lineId = line.Items[0].GetProperty("id").GetGuid();
        await StageAllAsync(session, new { proposalId = lessons, kind = "datedChange", lineId, month = 6, amount = "450.00" });
        Guid[] ids = [first, clash, lessons];
        JsonElement before = await ReadBudgetAsync(session);

        ToolResult previewed = await session.CallAsync("preview_proposals", new { year = session.Year, proposalIds = ids });
        ToolResult totals = await session.CallAsync("get_totals", new { year = session.Year });
        PlanDto app = await session.AskAsync(async (BudgetPlanHandlers plan) => (await plan.GetAsync(session.Year, ids, Cancellation)).Value);
        BudgetViewDto household = await session.AskAsync(async (BudgetViewHandlers views) => (await views.GetHouseholdAsync(session.Year, Cancellation, ids)).Value);
        BudgetViewDto member = await session.AskAsync(async (BudgetViewHandlers views) => (await views.GetMemberAsync(session.Year, other, Cancellation, ids)).Value);
        RentalViewDto unit = await session.AskAsync(async (RentalViewHandlers views) => (await views.GetAsync(session.Year, home.Unit, Cancellation, ids)).Value);

        ItShouldSayWhichAreAppliedAndWhyOneIsNot();
        ItShouldGiveTheMonthsTheAppShows();
        ItShouldGiveTheTotalsTheAppShows();
        ItShouldLeaveTheBudgetAsItWas(before, await ReadBudgetAsync(session));

        void ItShouldSayWhichAreAppliedAndWhyOneIsNot()
        {
            JsonElement[] proposals = [.. previewed.Json.GetProperty("proposals").EnumerateArray()];
            proposals.Select(p => (p.GetProperty("id").GetGuid(), p.GetProperty("applied").GetBoolean()))
                .ShouldBe([(first, true), (clash, false), (lessons, true)]);
            ProposalConflictDto conflict = proposals[1].GetProperty("conflict").Deserialize<ProposalConflictDto>(Web)!;
            JsonSerializer.Serialize(conflict, Web).ShouldBe(JsonSerializer.Serialize(app.Proposals![1].Conflict, Web));
            (conflict.ProposalId, conflict.LineId).ShouldBe((first, home.Rent));
        }

        void ItShouldGiveTheMonthsTheAppShows()
        {
            JsonElement[] lines = [.. previewed.Json.GetProperty("lines").EnumerateArray()];
            lines.Select(l => l.GetProperty("lineId").GetGuid()).ShouldBe([home.Rent, home.Water, lineId], ignoreOrder: true);
            foreach (JsonElement shown in lines)
            {
                PlanLineDto expected = app.Categories.SelectMany(c => c.Lines).Single(l => l.Id == shown.GetProperty("lineId").GetGuid());
                Decimals(shown, "months").ShouldBe(expected.Months);
                (shown.TryGetProperty("storedMonths", out JsonElement stored) && stored.ValueKind == JsonValueKind.Array ? Decimals(shown, "storedMonths") : null)
                    .ShouldBe(expected.StoredMonths);
            }

            Decimals(lines.Single(l => l.GetProperty("lineId").GetGuid() == lineId), "months").ShouldBe([0, 0, 0, 0, 0, 450, 450, 450, 450, 450, 450, 450]);
        }

        void ItShouldGiveTheTotalsTheAppShows()
        {
            JsonElement with = previewed.Json.GetProperty("previewed");
            JsonElement[] months = [.. with.GetProperty("household").EnumerateArray()];
            months.Select(m => Rands(m, "net")).ShouldBe(household.Totals.NetPlanned);
            months.Select(m => Rands(m, "expenses")).ShouldBe(household.Totals.ExpensesPlanned);
            with.GetProperty("members").EnumerateArray().Single(m => m.GetProperty("memberId").GetGuid() == other)
                .GetProperty("months").EnumerateArray().Select(m => Rands(m, "expenses")).ShouldBe(member.Totals.ExpensesPlanned);
            member.Totals.ExpensesPlanned[6].ShouldBeGreaterThan(0);
            with.GetProperty("rentalUnits").EnumerateArray().Single(u => u.GetProperty("rentalUnitId").GetGuid() == home.Unit)
                .GetProperty("months").EnumerateArray().Select(m => Rands(m, "profit")).ShouldBe(unit.Months.Select(m => m.ProfitPlanned));
            unit.Months[6].ProfitPlanned.ShouldBeLessThan(0);
            previewed.Json.GetProperty("stored").GetProperty("household").GetRawText().ShouldBe(totals.Json.GetProperty("household").GetRawText());
        }
    }

    [Test]
    public async Task GivenAProposalMadeThroughTheTools_WhenAMemberOpensTheProposalsList()
    {
        await using Session session = await Session.StartAsync(fixture, InMay);
        Household home = await SetUpHouseholdAsync(session);
        Guid proposal = await AddProposalAsync(session, "Dearer rent");
        await StageAllAsync(session, ItemFor(home, proposal, ProposalChangeKind.DatedChange), ItemFor(home, proposal, ProposalChangeKind.NewLine));
        await using PostgresTestWebApplicationFactory app = fixture.CreateFactory(new Dictionary<string, string?> { ["Features:Budget"] = "true" }, InMay(session.Year));
        using HttpClient client = await app.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        IHtmlDocument page = await (await client.GetAsync($"/budgets?year={session.Year}&panel=proposals&open=all", Cancellation)).DocumentAsync();

        IElement row = page.ByTestId("budget-proposals-list").QuerySelectorAll("[data-testid='budget-proposal']").ShouldHaveSingleItem();
        row.ByTestId("budget-proposal-name").TextContent.Trim().ShouldBe("Dearer rent");
        row.GetAttribute("data-agent").ShouldBe("false");
        string[] changes = [.. row.QuerySelectorAll("[data-testid='budget-proposal-change-text']").Select(c => c.TextContent)];
        changes.Length.ShouldBe(2);
        changes[0].ShouldContain("Rent");
        changes[1].ShouldContain("Lessons");
    }

    // What an item of each kind needs. A kind with no item here fails the test that goes through them all
    private static object ItemFor(Household home, Guid proposalId, ProposalChangeKind kind) => kind switch
    {
        ProposalChangeKind.DatedChange => new { proposalId, kind = "datedChange", lineId = home.Rent, month = 6, amount = "5200.00" },
        ProposalChangeKind.EventAmount => new { proposalId, kind = "eventAmount", lineId = home.Service, month = 9, amount = "2400.00" },
        ProposalChangeKind.Override => new { proposalId, kind = "override", lineId = home.Rent, month = 7, amount = "0" },
        ProposalChangeKind.YearlyChange => new { proposalId, kind = "yearlyChange", lineId = home.Rent, month = 7, percent = 6 },
        ProposalChangeKind.SeasonalVariation => new { proposalId, kind = "seasonalVariation", lineId = home.Water, months = new[] { 6, 7 }, amount = "-50.00" },
        ProposalChangeKind.ConditionalChange => new { proposalId, kind = "conditionalChange", lineId = home.Rent, triggerId = home.School, percent = 10 },
        ProposalChangeKind.PayersChange => new { proposalId, kind = "payersChange", lineId = home.Rent, month = 7, payers = Payers(home.Member, 100) },
        ProposalChangeKind.RentalShareChange => new { proposalId, kind = "rentalShareChange", lineId = home.Rent, month = 7, rentalUnitId = home.Unit, percent = 40 },
        ProposalChangeKind.PercentageChange => new { proposalId, kind = "percentageChange", lineId = home.Water, percentage = new { rate = 10, baseLineId = home.Rent } },
        ProposalChangeKind.NewLine => new
        {
            proposalId,
            kind = "newLine",
            line = new
            {
                categoryId = home.Category,
                name = "Lessons",
                direction = "expense",
                lineType = "fixed",
                payers = Payers(home.Member, 100),
                beneficiary = new { household = true }
            }
        },
        ProposalChangeKind.NewTrigger => new { proposalId, kind = "newTrigger", name = "New job", month = 9 },
        ProposalChangeKind.TriggerChange => new { proposalId, kind = "triggerChange", triggerId = home.School, month = 10 },
        ProposalChangeKind.Removal => new { proposalId, kind = "removal", lineId = home.Rent, removes = new { kind = "override", month = 11 } },
        ProposalChangeKind.TriggeredPayers => new { proposalId, kind = "triggeredPayers", lineId = home.Rent, triggerId = home.School, payers = Payers(home.Member, 100) },
        ProposalChangeKind.TriggeredRentalShare => new { proposalId, kind = "triggeredRentalShare", lineId = home.Rent, triggerId = home.School, rentalUnitId = home.Unit, percent = 40 },
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "add_proposal_changes needs an item for this kind.")
    };

    // Rent at R5 000 with an override in November, Water at R300 and an event line, Service, from May. School is expected in August
    private static async Task<Household> SetUpHouseholdAsync(Session session)
    {
        (Guid category, Guid rent, Guid water) = await session.AddTwoLinesAsync();
        Guid service = (await session.AddLineAsync(category, "Service", Payers(session.Member.Id.Value, 100), new { household = true }, lineType: "event")).Id;
        (await session.CommitAsync(5, new[] { new { lineId = rent, amount = "5000.00" }, new { lineId = water, amount = "300.00" } })).IsError.ShouldBeFalse();
        (await session.CallListAsync("set_overrides", new[] { new { lineId = rent, month = 11, amount = "1.00" } })).IsError.ShouldBeFalse();
        Guid school = await session.AddTriggerInTheAppAsync("New school", 8);
        ToolResult unit = await session.CallListAsync("add_rental_units", new[] { new { name = Unique("Cottage") } });

        return new Household(session.Member.Id.Value, category, rent, water, service, school, unit.Items[0].GetProperty("id").GetGuid());
    }

    private static async Task<Guid> AddProposalAsync(Session session, string name)
    {
        ToolResult added = await session.CallListAsync("add_proposals", new[] { new { name } });
        Counts(added).ShouldBe((1, 0), added.Text);
        return added.Items[0].GetProperty("id").GetGuid();
    }

    private static async Task StageAllAsync(Session session, params object[] items)
    {
        ToolResult staged = await session.CallListAsync("add_proposal_changes", items);
        Counts(staged).ShouldBe((items.Length, 0), staged.Text);
    }

    // The proposals as the app lists them
    private static async Task<IReadOnlyList<ProposalDto>> AllProposalsAsync(Session session) =>
        (await session.AskAsync((BudgetProposalHandlers proposals) => proposals.ListAsync(session.Year, Cancellation))).ShouldNotBeNull();

    private static async Task<ProposalDto> ListedAsync(Session session, Guid proposalId) =>
        (await AllProposalsAsync(session)).Single(p => p.Id == proposalId);

    private static async Task<JsonElement> ReadBudgetAsync(Session session) =>
        (await session.CallAsync("get_budget", new { year = session.Year })).Json;

    private static void ItShouldLeaveTheBudgetAsItWas(JsonElement before, JsonElement after)
    {
        after.GetProperty("categories").GetRawText().ShouldBe(before.GetProperty("categories").GetRawText());
        after.GetProperty("triggers").GetRawText().ShouldBe(before.GetProperty("triggers").GetRawText());
    }

    private static (int Accepted, int Refused) Counts(ToolResult result)
    {
        result.IsError.ShouldBeFalse(result.Text);
        return (result.Json.GetProperty("accepted").GetInt32(), result.Json.GetProperty("refused").GetInt32());
    }

    private static decimal[] Decimals(JsonElement of, string property) => [.. of.GetProperty(property).EnumerateArray().Select(m => m.GetDecimal())];

    private static decimal Rands(JsonElement month, string property) =>
        decimal.Parse(month.GetProperty(property).GetString()!, System.Globalization.CultureInfo.InvariantCulture);

    private sealed record Household(Guid Member, Guid Category, Guid Rent, Guid Water, Guid Service, Guid School, Guid Unit);
}
