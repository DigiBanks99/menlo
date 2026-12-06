using Menlo.AI.Analysis;
using Menlo.AI.Configuration;
using Menlo.AI.Interfaces;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using System.Text.Json;

namespace Menlo.AI.Tests.Services;

/// <summary>
/// Pass 2: the prompt the model is given, the schema it must answer in, and what is made of its answer.
/// </summary>
public sealed class YearAnalystTests
{
    private static readonly LineId Rent = new(Guid.NewGuid());
    private static readonly LineId Food = new(Guid.NewGuid());
    private static readonly decimal[] Flat = [.. Enumerable.Repeat(1000m, 12)];

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private static YearAnalysisInput Input(bool foodCanBeCut = true, IReadOnlyList<Finding>? findings = null) => new(
        2026,
        5,
        [
            new AnalysisLine(Rent, "Rent", LineDirection.Expense, LineType.Fixed, false, Flat),
            new AnalysisLine(Food, "Food", LineDirection.Expense, LineType.Variable, foodCanBeCut, Flat)
        ],
        [new AnalysisNet("Ann", [-500m, .. Enumerable.Repeat(100m, 11)]), new AnalysisNet("Household", Flat)],
        findings ?? []);

    [Test]
    public async Task AValidReplyBecomesAnAnalysisWithKeysMappedBackToLinesAndNets()
    {
        YearAnalyst analyst = Analyst(Reply("""
            {"negativeNets":[{"net":"N1","month":1,"reason":"Rent and food outrun Ann's pay."}],
             "causes":[{"line":"L1","reason":"Rent is the biggest line."}],
             "roomToCut":[{"line":"L2","reason":"Food has slack."}]}
            """));

        CSharpFunctionalExtensions.Result<YearAnalysis, ModelPassError> result = await analyst.AnalyseAsync(Input(), Cancellation);

        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldSatisfyAllConditions(
            a => a.NegativeNets.ShouldBe([new NegativeNet("Ann", 1, "Rent and food outrun Ann's pay.")]),
            a => a.Causes.ShouldBe([new LineNote(Rent, "Rent is the biggest line.")]),
            a => a.RoomToCut.ShouldBe([new LineNote(Food, "Food has slack.")]));
    }

    [Test]
    public async Task AnEmptyAnalysisIsValid()
    {
        CSharpFunctionalExtensions.Result<YearAnalysis, ModelPassError> result = await Analyst(Reply("""{"negativeNets":[],"causes":[],"roomToCut":[]}""")).AnalyseAsync(Input(), Cancellation);

        result.IsSuccess.ShouldBeTrue();
        result.Value.NegativeNets.ShouldBeEmpty();
    }

    [Test]
    public async Task OnlyOneModelCallIsMadeAndItAsksForStructuredOutput()
    {
        ChatOptions? seen = null;
        IChatClient chat = Substitute.For<IChatClient>();
        chat.GetResponseAsync(default!, default, default)
            .ReturnsForAnyArgs(call =>
            {
                seen = call.ArgAt<ChatOptions?>(1);
                return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, """{"negativeNets":[],"causes":[],"roomToCut":[]}""")));
            });

        await new YearAnalyst(chat, Gate(), Options(), NullLogger<YearAnalyst>.Instance).AnalyseAsync(Input(), Cancellation);

        await chat.ReceivedWithAnyArgs(1).GetResponseAsync(default!, default, default);
        seen.ShouldNotBeNull().ResponseFormat.ShouldBeOfType<ChatResponseFormatJson>().SchemaName.ShouldBe(YearAnalyst.SchemaName);
    }

    [Test]
    [Arguments("not json")]
    [Arguments("")]
    [Arguments("""{"negativeNets":[],"causes":[]}""")]
    [Arguments("""{"negativeNets":[{"net":"N9","month":1,"reason":"x"}],"causes":[],"roomToCut":[]}""")]
    [Arguments("""{"negativeNets":[{"net":"N1","month":13,"reason":"x"}],"causes":[],"roomToCut":[]}""")]
    [Arguments("""{"negativeNets":[],"causes":[{"line":"L3","reason":"x"}],"roomToCut":[]}""")]
    [Arguments("""{"negativeNets":[],"causes":[{"line":"L1","reason":" "}],"roomToCut":[]}""")]
    [Arguments("""{"negativeNets":[],"causes":[],"roomToCut":[{"line":"L1","reason":"Rent can't be cut."}]}""")]
    public async Task AReplyThatIsNotTheStructureAskedForFailsThePass(string reply)
    {
        CSharpFunctionalExtensions.Result<YearAnalysis, ModelPassError> result = await Analyst(Reply(reply)).AnalyseAsync(Input(), Cancellation);

        result.IsFailure.ShouldBeTrue();
        result.Error.Failure.ShouldBe(ModelPassFailure.Invalid);
    }

    [Test]
    public async Task AModelThatCannotBeReachedFailsThePassAsUnavailable()
    {
        IChatClient chat = Substitute.For<IChatClient>();
        chat.GetResponseAsync(default!, default, default).ReturnsForAnyArgs<Task<ChatResponse>>(_ => throw new HttpRequestException("refused"));

        CSharpFunctionalExtensions.Result<YearAnalysis, ModelPassError> result = await new YearAnalyst(chat, Gate(), Options(), NullLogger<YearAnalyst>.Instance).AnalyseAsync(Input(), Cancellation);

        result.Error.Failure.ShouldBe(ModelPassFailure.Unavailable);
    }

    [Test]
    public async Task AModelThatTakesTooLongFailsThePassAsTimedOut()
    {
        IChatClient chat = Substitute.For<IChatClient>();
        chat.GetResponseAsync(default!, default, default).ReturnsForAnyArgs(async call =>
        {
            await Task.Delay(Timeout.Infinite, call.ArgAt<CancellationToken>(2));
            return new ChatResponse();
        });

        CSharpFunctionalExtensions.Result<YearAnalysis, ModelPassError> result = await new YearAnalyst(chat, Gate(), Options(TimeSpan.FromMilliseconds(50)), NullLogger<YearAnalyst>.Instance)
            .AnalyseAsync(Input(), Cancellation);

        result.Error.Failure.ShouldBe(ModelPassFailure.TimedOut);
    }

    [Test]
    public async Task TheTimeoutDoesNotRunWhileTheCallWaitsForTheGate()
    {
        TaskCompletionSource<IDisposable> open = new();
        IModelGate gate = Substitute.For<IModelGate>();
        gate.EnterAsync(default).ReturnsForAnyArgs(open.Task);
        IChatClient chat = Substitute.For<IChatClient>();
        chat.GetResponseAsync(default!, default, default).ReturnsForAnyArgs(
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, """{"negativeNets":[],"causes":[],"roomToCut":[]}"""))));

        Task<CSharpFunctionalExtensions.Result<YearAnalysis, ModelPassError>> pending =
            new YearAnalyst(chat, gate, Options(TimeSpan.FromMilliseconds(50)), NullLogger<YearAnalyst>.Instance).AnalyseAsync(Input(), Cancellation);
        await Task.Delay(200, Cancellation);
        open.SetResult(Substitute.For<IDisposable>());

        (await pending).IsSuccess.ShouldBeTrue();
    }

    [Test]
    public void ThePromptOffersKeysMarksWhatCanBeCutAndQuotesTheFindings()
    {
        Finding finding = new(
            Food, "Food", LineDirection.Expense, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse, "Food came to R3 000 against R2 500.");

        string prompt = YearAnalyst.BuildPrompt(Input(findings: [finding]));

        prompt.ShouldSatisfyAllConditions(
            p => p.ShouldContain("N1: Ann: -500 100"),
            p => p.ShouldContain("N2: Household:"),
            p => p.ShouldContain("L1: Rent (expense, fixed): 1000"),
            p => p.ShouldContain("L2: Food (expense, variable, CAN BE CUT): 1000"),
            p => p.ShouldContain("L2: Food came to R3 000 against R2 500."),
            p => p.ShouldNotContain(Food.Value.ToString()));
    }

    [Test]
    public void TheSchemaOnlyOffersLinesThatCanBeCutAsHavingRoom()
    {
        JsonElement schema = YearAnalyst.BuildSchema(Input());

        schema.GetProperty("properties").GetProperty("roomToCut").GetProperty("items").GetProperty("properties")
            .GetProperty("line").GetProperty("enum").EnumerateArray().Select(e => e.GetString()).ShouldBe(["L2"]);
        schema.GetProperty("properties").GetProperty("negativeNets").GetProperty("items").GetProperty("properties")
            .GetProperty("net").GetProperty("enum").EnumerateArray().Select(e => e.GetString()).ShouldBe(["N1", "N2"]);
    }

    [Test]
    public void TheSchemaAllowsNoRoomToCutWhenNothingCanBeCut()
    {
        JsonElement schema = YearAnalyst.BuildSchema(Input(foodCanBeCut: false));

        schema.GetProperty("properties").GetProperty("roomToCut").GetProperty("maxItems").GetInt32().ShouldBe(0);
    }

    private static YearAnalyst Analyst(IChatClient chat) => new(chat, Gate(), Options(), NullLogger<YearAnalyst>.Instance);

    private static IModelGate Gate()
    {
        IModelGate gate = Substitute.For<IModelGate>();
        gate.EnterAsync(default).ReturnsForAnyArgs(Task.FromResult(Substitute.For<IDisposable>()));
        return gate;
    }

    private static IOptions<AiSettings> Options(TimeSpan? passTimeout = null) =>
        Microsoft.Extensions.Options.Options.Create(new AiSettings { AnalysisTimeout = passTimeout ?? TimeSpan.FromMinutes(1) });

    private static IChatClient Reply(string json)
    {
        IChatClient chat = Substitute.For<IChatClient>();
        chat.GetResponseAsync(default!, default, default)
            .ReturnsForAnyArgs(Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, json))));
        return chat;
    }
}
