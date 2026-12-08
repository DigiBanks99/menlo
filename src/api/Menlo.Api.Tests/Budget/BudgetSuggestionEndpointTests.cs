using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Application.Budget;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// The agent's suggestions as the proposal endpoints show them, against a real PostgreSQL database: the marker, trigger
/// and reason on a proposal, and the dismissal memory a dismiss leaves. A run offers suggestions through
/// <c>BudgetProposalHandlers.SuggestAsync</c>, which has no endpoint, so these tests call it.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
public sealed class BudgetSuggestionEndpointTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static DateTimeOffset MayOf(int year) => new(year, 5, 10, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task TheListMarksASuggestionWithItsTriggerAndReasonAndLeavesAMembersProposalUnmarked()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        LineDto water = await SetUpAsync(factory, client, year);
        (await client.PostAsJsonAsync($"/api/budgets/{year}/proposals", new CreateProposalRequest("Holiday"), Cancellation))
            .EnsureSuccessStatusCode();
        SuggestionResultDto made = await SuggestAsync(factory, year, water.Id, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse);

        IReadOnlyList<ProposalDto> listed = (await client.GetFromJsonAsync<IReadOnlyList<ProposalDto>>(
            $"/api/budgets/{year}/proposals", Json, Cancellation)).ShouldNotBeNull();

        made.Outcome.ShouldBe(SuggestionOutcome.Created);
        listed.Select(p => p.Name).ShouldBe(["Holiday", "Plan for what Water costs"]);
        listed[0].Suggestion.ShouldBeNull();
        listed[1].Suggestion.ShouldNotBeNull().ShouldSatisfyAllConditions(
            s => s.Trigger.ShouldBe(SuggestionTrigger.VariableOverTrend),
            s => s.LineId.ShouldBe(water.Id),
            s => s.Band.ShouldBe(VarianceBand.Worse),
            s => s.Reason.ShouldBe("Water was R640 against R500 planned."),
            s => s.WorkedOn.ShouldBeFalse());
    }

    [Test]
    public async Task TheJsonShowsTheTriggerAndBandAsText()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        LineDto water = await SetUpAsync(factory, client, year);
        await SuggestAsync(factory, year, water.Id, SuggestionTrigger.ProvisionOver, VarianceBand.WellWorse);

        string body = await client.GetStringAsync($"/api/budgets/{year}/proposals", Cancellation);

        using JsonDocument document = JsonDocument.Parse(body);
        JsonElement suggestion = document.RootElement[0].GetProperty("suggestion");
        suggestion.GetProperty("trigger").GetString().ShouldBe("ProvisionOver");
        suggestion.GetProperty("band").GetString().ShouldBe("WellWorse");
    }

    [Test]
    public async Task ASuggestionIsStoredWithItsMarkerAndSurvivesAReload()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        LineDto water = await SetUpAsync(factory, client, year);

        await SuggestAsync(factory, year, water.Id, SuggestionTrigger.FixedAmountChanged, VarianceBand.Worse);
        BudgetAggregate stored = await StoredAsync(factory, year);

        stored.Proposals.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            p => p.IsSuggestion.ShouldBeTrue(),
            p => p.Trigger.ShouldBe(SuggestionTrigger.FixedAmountChanged),
            p => p.SuggestedLineId!.Value.Value.ShouldBe(water.Id),
            p => p.Band.ShouldBe(VarianceBand.Worse),
            p => p.WorkedOn.ShouldBeFalse());
    }

    [Test]
    public async Task DismissingASuggestionRemembersItAndTheAgentDoesNotMakeItAgain()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        LineDto water = await SetUpAsync(factory, client, year);
        SuggestionResultDto made = await SuggestAsync(factory, year, water.Id, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse);

        HttpResponseMessage dismissed = await client.DeleteAsync($"/api/budgets/{year}/proposals/{made.Proposal!.Id}", Cancellation);
        SuggestionResultDto again = await SuggestAsync(factory, year, water.Id, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse);
        BudgetAggregate stored = await StoredAsync(factory, year);

        dismissed.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        again.ShouldSatisfyAllConditions(
            a => a.Outcome.ShouldBe(SuggestionOutcome.Remembered),
            a => a.Proposal.ShouldBeNull());
        stored.Proposals.ShouldBeEmpty();
        stored.DismissedSuggestions.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            d => d.LineId.Value.ShouldBe(water.Id),
            d => d.Trigger.ShouldBe(SuggestionTrigger.VariableOverTrend),
            d => d.Band.ShouldBe(VarianceBand.Worse));
    }

    [Test]
    public async Task ADismissedSuggestionComesBackWhenTheLineIsDoingWorse()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        LineDto water = await SetUpAsync(factory, client, year);
        SuggestionResultDto made = await SuggestAsync(factory, year, water.Id, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse);
        await client.DeleteAsync($"/api/budgets/{year}/proposals/{made.Proposal!.Id}", Cancellation);

        SuggestionResultDto worse = await SuggestAsync(factory, year, water.Id, SuggestionTrigger.VariableOverTrend, VarianceBand.WellWorse);

        worse.Outcome.ShouldBe(SuggestionOutcome.Created);
        worse.Proposal!.Suggestion!.Band.ShouldBe(VarianceBand.WellWorse);
    }

    [Test]
    public async Task ASuggestionIsReplacedWhenTheFiguresMoveButNotOneAMemberRenamed()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        LineDto water = await SetUpAsync(factory, client, year);
        SuggestionResultDto first = await SuggestAsync(factory, year, water.Id, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse);

        SuggestionResultDto replaced = await SuggestAsync(factory, year, water.Id, SuggestionTrigger.VariableOverTrend, VarianceBand.WellWorse);
        (await client.PatchAsJsonAsync(
            $"/api/budgets/{year}/proposals/{first.Proposal!.Id}", new RenameProposalRequest("Mine"), Cancellation)).EnsureSuccessStatusCode();
        SuggestionResultDto leftAlone = await SuggestAsync(factory, year, water.Id, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse);
        IReadOnlyList<ProposalDto> listed = (await client.GetFromJsonAsync<IReadOnlyList<ProposalDto>>(
            $"/api/budgets/{year}/proposals", Json, Cancellation)).ShouldNotBeNull();

        replaced.ShouldSatisfyAllConditions(
            r => r.Outcome.ShouldBe(SuggestionOutcome.Replaced),
            r => r.Proposal!.Id.ShouldBe(first.Proposal.Id));
        leftAlone.Outcome.ShouldBe(SuggestionOutcome.LeftAlone);
        listed.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            p => p.Name.ShouldBe("Mine"),
            p => p.Suggestion!.WorkedOn.ShouldBeTrue(),
            p => p.Suggestion!.Band.ShouldBe(VarianceBand.WellWorse));
    }

    [Test]
    public async Task AnIncomeLineCantBeSuggestedFor()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        LineDto water = await SetUpAsync(factory, client, year);
        LineDto income = await AddLineAsync(factory, client, year, water.CategoryId, "Rent received", LineDirection.Income);

        Result<SuggestionResultDto, BudgetError> result = await TrySuggestAsync(
            factory, year, income.Id, SuggestionTrigger.VariableUnderTrend, VarianceBand.Worse);

        result.Error.ShouldBeOfType<SuggestionNotAllowedError>();
        (await StoredAsync(factory, year)).Proposals.ShouldBeEmpty();
    }

    [Test]
    public async Task ASuggestionForAYearWithNoBudgetIsRefused()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, MayOf(year));

        Result<SuggestionResultDto, BudgetError> result = await TrySuggestAsync(
            factory, year, Guid.NewGuid(), SuggestionTrigger.EventMissed, VarianceBand.Worse);

        result.Error.ShouldBeOfType<BudgetNotFoundError>();
    }

    private static async Task<SuggestionResultDto> SuggestAsync(
        PostgresTestWebApplicationFactory factory, int year, Guid lineId, SuggestionTrigger trigger, VarianceBand band) =>
        (await TrySuggestAsync(factory, year, lineId, trigger, band)).Value;

    private static async Task<Result<SuggestionResultDto, BudgetError>> TrySuggestAsync(
        PostgresTestWebApplicationFactory factory, int year, Guid lineId, SuggestionTrigger trigger, VarianceBand band)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        BudgetProposalHandlers handlers = scope.ServiceProvider.GetRequiredService<BudgetProposalHandlers>();
        string reason = trigger == SuggestionTrigger.VariableOverTrend && band == VarianceBand.Worse
            ? "Water was R640 against R500 planned."
            : $"Water is {band}.";
        return await handlers.SuggestAsync(
            year,
            new SuggestRequest(lineId, trigger, band, "Plan for what Water costs", reason),
            Cancellation);
    }

    private static async Task<BudgetAggregate> StoredAsync(PostgresTestWebApplicationFactory factory, int year)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        return await context.Budgets.AsNoTracking().SingleAsync(b => b.Year == year, Cancellation);
    }

    private static async Task<LineDto> SetUpAsync(PostgresTestWebApplicationFactory factory, HttpClient client, int year)
    {
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        HttpResponseMessage categoryResponse = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/categories", new AddCategoryRequest("Home"), Cancellation);
        categoryResponse.EnsureSuccessStatusCode();
        CategoryDto home = (await categoryResponse.Content.ReadFromJsonAsync<CategoryDto>(Json, Cancellation)).ShouldNotBeNull();
        return await AddLineAsync(factory, client, year, home.Id, "Water", LineDirection.Expense);
    }

    private static async Task<LineDto> AddLineAsync(
        PostgresTestWebApplicationFactory factory, HttpClient client, int year, Guid categoryId, string name, LineDirection direction)
    {
        User member = await UserApiTestData.ProvisionUserAsync(
            factory.Services,
            externalId: $"external-{Guid.NewGuid():N}",
            email: $"member-{Guid.NewGuid():N}@menlo.app",
            displayName: "Suggestion Member");
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(
                categoryId,
                name,
                direction,
                LineType.Variable,
                [new PayerDto(member.Id.Value, 100)],
                new BeneficiaryDto(Household: true)),
            Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LineDto>(Json, Cancellation)).ShouldNotBeNull();
    }
}
