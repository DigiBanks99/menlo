using Menlo.AI.Analysis;
using Menlo.AI.Configuration;
using Menlo.AI.Interfaces;
using Menlo.AI.Services;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using System.Text.Json;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.AI.Tests.Analysis;

/// <summary>
/// The analysis agent against a fake chat client that makes tool calls: which tools it is given, the order they must be
/// used in, the shape of what it answers, and how the model gate, the timeout and the iteration cap apply.
/// </summary>
public sealed class AnalysisAgentTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly UserId Pieter = UserId.NewId();
    private static readonly DateOnly June = new(2027, 6, 1);

    private const string Empty = """{"negativeNets":[],"causes":[],"roomToCut":[]}""";

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    // Ordered as the agent keys them: expenses by name after income: Salary is L1, Bond L2, Food L3
    private const string Salary = "L1";
    private const string Bond = "L2";
    private const string Food = "L3";

    [Test]
    public async Task TheAgentReadsLinesThenTheWholeYearAndAnswersWithTheBreakdownAndItsFindings()
    {
        (YearAnalysisInput input, LineId food) = SetUp();
        FakeChat chat = new(
            Call("line_over_period", new() { ["line"] = Food, ["fromMonth"] = 1, ["toMonth"] = 12 }),
            Call("previous_years", new() { ["line"] = Food, ["yearsBack"] = 2 }),
            Call("whole_year", []),
            Say("""
                {"negativeNets":[{"net":"Pieter","month":6,"reason":"Food and the bond outrun his share of the pay."}],
                 "causes":[{"line":"L3","reason":"Food runs over in the winter months every year."}],
                 "roomToCut":[{"line":"L3","reason":"Food is the only line that can be cut."}]}
                """));

        CSharpFunctionalExtensions.Result<YearAnalysis, ModelPassError> result = await Agent(chat).AnalyseAsync(input, Cancellation);

        result.IsSuccess.ShouldBeTrue();
        YearNets expected = YearNets.Read(input.Budget, June, MemberActuals.None, input.Members);
        result.Value.ShouldSatisfyAllConditions(
            a => a.NegativeNets.ShouldBe([new NegativeNet("Pieter", 6, "Food and the bond outrun his share of the pay.")]),
            a => a.Causes.ShouldBe([new LineNote(food, "Food runs over in the winter months every year.")]),
            a => a.RoomToCut.ShouldBe([new LineNote(food, "Food is the only line that can be cut.")]),
            a => a.WholeYear.Nets.Select(n => n.Name).ShouldBe(expected.Nets.Select(n => n.Name)),
            a => a.WholeYear.Nets.SelectMany(n => n.Planned).ShouldBe(expected.Nets.SelectMany(n => n.Planned)));
    }

    [Test]
    public async Task TheAgentIsGivenTheThreeToolsTheInstructionsAndAShapedReplyWithThinkingOff()
    {
        (YearAnalysisInput input, _) = SetUp();
        FakeChat chat = new(Call("line_over_period", new() { ["line"] = Food, ["fromMonth"] = 1, ["toMonth"] = 12 }), Call("previous_years", new() { ["line"] = Food }), Call("whole_year", []), Say(Empty));

        await Agent(chat).AnalyseAsync(input, Cancellation);

        ChatOptions options = chat.Requests[0].Options.ShouldNotBeNull();
        string instructions = options.Instructions ?? string.Empty;
        string prompt = string.Concat(chat.Requests[0].Messages.Where(m => m.Role == ChatRole.User).Select(m => m.Text));
        ChatResponseFormatJson format = options.ResponseFormat.ShouldBeOfType<ChatResponseFormatJson>();
        JsonElement schema = format.Schema!.Value;

        ItShouldOfferExactlyTheThreeTools();
        ItShouldTellTheAgentHowToFindSeasonalTrends();
        ItShouldOfferTheLinesByKeyAndTheRulesFindings();
        ItShouldLimitTheReplyToTheNetsAndLinesOffered();
        ItShouldAskTheModelNotToThink();

        void ItShouldOfferExactlyTheThreeTools() =>
            options.Tools!.OfType<AIFunction>().Select(t => t.Name).ShouldBe(["line_over_period", "previous_years", "whole_year"]);

        void ItShouldTellTheAgentHowToFindSeasonalTrends() => instructions.ShouldSatisfyAllConditions(
            i => i.ShouldContain("same months in the previous years"),
            i => i.ShouldContain("seasonal"),
            i => i.ShouldContain("whole_year"));

        void ItShouldOfferTheLinesByKeyAndTheRulesFindings() => prompt.ShouldSatisfyAllConditions(
            p => p.ShouldContain("L3: Food (expense, variable, CAN BE CUT)"),
            p => p.ShouldContain("L1: Salary (income, fixed)"),
            p => p.ShouldContain("- Household"),
            p => p.ShouldContain("What the rules found:"),
            p => p.ShouldContain("L3: Food is running over."));

        void ItShouldLimitTheReplyToTheNetsAndLinesOffered()
        {
            format.SchemaName.ShouldBe(AnalysisAgent.SchemaName);
            JsonElement properties = schema.GetProperty("properties");
            Enum(properties.GetProperty("negativeNets"), "net").ShouldBe(["Pieter", "Wilma", "Household"]);
            Enum(properties.GetProperty("causes"), "line").ShouldBe(["L1", "L2", "L3"]);
            Enum(properties.GetProperty("roomToCut"), "line").ShouldBe(["L3"]);
        }

        void ItShouldAskTheModelNotToThink() => options.RawRepresentationFactory.ShouldNotBeNull();
    }

    [Test]
    public async Task AWholeYearCallBeforeTheLinesAreReadIsRefusedAndTheAgentCorrectsItself()
    {
        (YearAnalysisInput input, _) = SetUp();
        FakeChat chat = new(
            Call("whole_year", []),
            Call("line_over_period", new() { ["line"] = Food, ["fromMonth"] = 1, ["toMonth"] = 12 }),
            Call("whole_year", []),
            Call("previous_years", new() { ["line"] = Food }),
            Call("whole_year", []),
            Say(Empty));

        CSharpFunctionalExtensions.Result<YearAnalysis, ModelPassError> result = await Agent(chat).AnalyseAsync(input, Cancellation);

        string[] answers = [.. chat.ToolAnswers("whole_year")];
        result.IsSuccess.ShouldBeTrue();
        answers.Length.ShouldBe(3);
        answers[0].ShouldContain("\"status\":\"refused\"");
        answers[0].ShouldContain("previous_years");
        answers[1].ShouldContain("\"status\":\"refused\"");
        answers[2].ShouldContain("\"status\":\"ok\"");
    }

    [Test]
    public async Task AnAnswerWithoutTheWholeYearHavingBeenReadFailsThePass()
    {
        (YearAnalysisInput input, _) = SetUp();
        FakeChat chat = new(
            Call("line_over_period", new() { ["line"] = Food, ["fromMonth"] = 1, ["toMonth"] = 12 }),
            Call("previous_years", new() { ["line"] = Food }),
            Say(Empty));

        CSharpFunctionalExtensions.Result<YearAnalysis, ModelPassError> result = await Agent(chat).AnalyseAsync(input, Cancellation);

        result.Error.Failure.ShouldBe(ModelPassFailure.Invalid);
    }

    [Test]
    public async Task AnAnswerAfterOnlyRefusedWholeYearCallsFailsThePass()
    {
        (YearAnalysisInput input, _) = SetUp();
        FakeChat chat = new(Call("whole_year", []), Say(Empty));

        CSharpFunctionalExtensions.Result<YearAnalysis, ModelPassError> result = await Agent(chat).AnalyseAsync(input, Cancellation);

        chat.ToolAnswers("whole_year").Single().ShouldContain("refused");
        result.Error.Failure.ShouldBe(ModelPassFailure.Invalid);
    }

    [Test]
    [Arguments("""{"negativeNets":[],"causes":[],"roomToCut":[{"line":"L2","reason":"Bond can't be cut."}]}""")]
    [Arguments("""{"negativeNets":[{"net":"Nobody","month":3,"reason":"x"}],"causes":[],"roomToCut":[]}""")]
    [Arguments("""{"negativeNets":[{"net":"Pieter","month":13,"reason":"x"}],"causes":[],"roomToCut":[]}""")]
    [Arguments("""{"negativeNets":[],"causes":[{"line":"L9","reason":"x"}],"roomToCut":[]}""")]
    [Arguments("""{"negativeNets":[],"causes":[{"line":"L1","reason":""}],"roomToCut":[]}""")]
    [Arguments("""{"negativeNets":[],"causes":[]}""")]
    [Arguments("Food is too high.")]
    public async Task AnAnswerNotInTheShapeAskedForFailsThePass(string reply)
    {
        (YearAnalysisInput input, _) = SetUp();
        FakeChat chat = new(
            Call("line_over_period", new() { ["line"] = Food, ["fromMonth"] = 1, ["toMonth"] = 12 }),
            Call("previous_years", new() { ["line"] = Food }),
            Call("whole_year", []),
            Say(reply));

        CSharpFunctionalExtensions.Result<YearAnalysis, ModelPassError> result = await Agent(chat).AnalyseAsync(input, Cancellation);

        result.Error.Failure.ShouldBe(ModelPassFailure.Invalid);
    }

    [Test]
    public async Task AModelThatDoesNotAnswerFailsThePassAsUnavailable()
    {
        (YearAnalysisInput input, _) = SetUp();
        FakeChat chat = new(Throw(new HttpRequestException("refused")));

        CSharpFunctionalExtensions.Result<YearAnalysis, ModelPassError> result = await Agent(chat).AnalyseAsync(input, Cancellation);

        result.Error.Failure.ShouldBe(ModelPassFailure.Unavailable);
    }

    [Test]
    public async Task ARunThatTakesLongerThanTheTimeoutFailsThePassAsTimedOut()
    {
        (YearAnalysisInput input, _) = SetUp();
        FakeChat chat = new(async token =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return new ChatResponse();
        });

        CSharpFunctionalExtensions.Result<YearAnalysis, ModelPassError> result = await Agent(chat, new AiSettings { AnalysisTimeout = TimeSpan.FromMilliseconds(100) }).AnalyseAsync(input, Cancellation);

        result.Error.Failure.ShouldBe(ModelPassFailure.TimedOut);
    }

    [Test]
    public async Task TheRunEntersTheGateOnceHoldsItThroughoutAndTheTimeoutStartsOnlyOnceItIsThrough()
    {
        (YearAnalysisInput input, _) = SetUp();
        ModelGate gate = new();
        FakeChat chat = new(
            Call("line_over_period", new() { ["line"] = Food, ["fromMonth"] = 1, ["toMonth"] = 12 }),
            Call("previous_years", new() { ["line"] = Food }),
            Call("whole_year", []),
            Say(Empty));
        IDisposable other = await gate.EnterAsync(Cancellation);

        Task<CSharpFunctionalExtensions.Result<YearAnalysis, ModelPassError>> run = Agent(chat, new AiSettings { AnalysisTimeout = TimeSpan.FromMilliseconds(300) }, gate)
            .AnalyseAsync(input, Cancellation);
        await Task.Delay(TimeSpan.FromMilliseconds(600), Cancellation);
        bool askedWhileWaiting = chat.Requests.Count > 0;
        other.Dispose();
        CSharpFunctionalExtensions.Result<YearAnalysis, ModelPassError> result = await run.WaitAsync(TimeSpan.FromSeconds(10), Cancellation);

        ItShouldNotAskTheModelWhileAnotherCallHoldsTheGate();
        ItShouldNotCountTheWaitAgainstTheTimeout();
        ItShouldReleaseTheGateWhenDone();

        void ItShouldNotAskTheModelWhileAnotherCallHoldsTheGate() => askedWhileWaiting.ShouldBeFalse();
        void ItShouldNotCountTheWaitAgainstTheTimeout() => result.IsSuccess.ShouldBeTrue();
        void ItShouldReleaseTheGateWhenDone() => gate.EnterAsync(Cancellation).IsCompleted.ShouldBeTrue();
    }

    [Test]
    public async Task ARunThatKeepsCallingToolsStopsAtTheIterationCap()
    {
        (YearAnalysisInput input, _) = SetUp();
        FakeChat chat = new(_ => Call("line_over_period", new() { ["line"] = Food, ["fromMonth"] = 1, ["toMonth"] = 12 }));

        CSharpFunctionalExtensions.Result<YearAnalysis, ModelPassError> result = await Agent(chat, new AiSettings { AnalysisMaxIterations = 3 }).AnalyseAsync(input, Cancellation);

        chat.Requests.Count.ShouldBeLessThanOrEqualTo(4);
        result.IsFailure.ShouldBeTrue();
    }

    private static string[] Enum(JsonElement array, string key) =>
        [.. array.GetProperty("items").GetProperty("properties").GetProperty(key).GetProperty("enum").EnumerateArray().Select(e => e.GetString()!)];

    private static Step Call(string tool, Dictionary<string, object?> arguments) =>
        _ => Task.FromResult(new ChatResponse(new ChatMessage(
            ChatRole.Assistant, [new FunctionCallContent(Guid.NewGuid().ToString("N"), tool, arguments)])));

    private static Step Say(string text) => _ => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, text)));

    private static Step Throw(Exception exception) => _ => Task.FromException<ChatResponse>(exception);

    private static AnalysisAgent Agent(IChatClient chat, AiSettings? settings = null, IModelGate? gate = null) =>
        new(chat, gate ?? new ModelGate(), Options.Create(settings ?? new AiSettings()), NullLogger<AnalysisAgent>.Instance);

    private static (YearAnalysisInput, LineId Food) SetUp()
    {
        BudgetAggregate budget = BudgetAggregate.Create(2027).Value;
        Category home = budget.AddCategory("Home", null).Value;
        HashSet<UserId> ids = [Wilma, Pieter];

        Line Add(string name, LineDirection direction, LineType type, bool canBeCut, params Payer[] payers) => budget.AddLine(
            new NewLine(home.Id, name, direction, type, payers, Beneficiary.Household, canBeCut),
            ids,
            new HashSet<BeneficiaryTagId>()).Value;

        Line salary = Add("Salary", LineDirection.Income, LineType.Fixed, false, new Payer(Wilma, 100));
        Line bond = Add("Bond", LineDirection.Expense, LineType.Fixed, false, new Payer(Wilma, 50), new Payer(Pieter, 50));
        Line food = Add("Food", LineDirection.Expense, LineType.Variable, true, new Payer(Pieter, 100));
        budget.Commit(
            1,
            [
                new LineAmount(salary.Id, Money.Create(9000, "ZAR").Value),
                new LineAmount(bond.Id, Money.Create(8000, "ZAR").Value),
                new LineAmount(food.Id, Money.Create(2000, "ZAR").Value)
            ],
            new DateOnly(2027, 1, 1));

        LineHistory history = new(
        [
            LineYear.Of(2027, food, Actuals.None),
            new LineYear(
                2026,
                LineId.NewId(),
                "Food",
                [.. Enumerable.Range(1, 12).Select(m => new LineMonth(m, Money.Create(1800m, "ZAR").Value, Money.Create(m is 6 or 7 ? 2600m : 1800m, "ZAR").Value))])
        ]);
        Finding finding = new(food.Id, "Food", LineDirection.Expense, SuggestionTrigger.VariableOverTrend, VarianceBand.Worse, "Food is running over.");
        Dictionary<UserId, string> members = new() { [Wilma] = "Wilma", [Pieter] = "Pieter" };

        return (
            new YearAnalysisInput(
                budget, June, Actuals.None, MemberActuals.None, members, new Dictionary<LineId, LineHistory> { [food.Id] = history }, [finding]),
            food.Id);
    }

    private delegate Task<ChatResponse> Step(CancellationToken cancellationToken);

    private sealed record Request(IReadOnlyList<ChatMessage> Messages, ChatOptions? Options);

    // Answers each call with the next step of its script, and keeps what it was asked. A script of one step to repeat is
    // given as a function of the call number
    private sealed class FakeChat : IChatClient
    {
        private readonly Func<int, Step> _script;
        private readonly List<Request> _requests = [];
        private int _next;

        public FakeChat(params Step[] steps) => _script = n => steps[Math.Min(n, steps.Length - 1)];

        public FakeChat(Func<int, Step> script) => _script = script;

        public IReadOnlyList<Request> Requests => _requests;

        // What the tool answered the agent, in order, read from the messages of the last request
        public IEnumerable<string> ToolAnswers(string tool)
        {
            ChatMessage[] last = [.. _requests[^1].Messages];
            Dictionary<string, string> names = last
                .SelectMany(m => m.Contents.OfType<FunctionCallContent>())
                .ToDictionary(c => c.CallId, c => c.Name);

            return last
                .SelectMany(m => m.Contents.OfType<FunctionResultContent>())
                .Where(r => names.GetValueOrDefault(r.CallId) == tool)
                .Select(r => r.Result?.ToString() ?? string.Empty);
        }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            _requests.Add(new Request([.. messages], options));
            return _script(_next++)(cancellationToken);
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
