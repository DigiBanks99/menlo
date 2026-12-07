using Menlo.AI.Analysis;
using Menlo.AI.Configuration;
using Menlo.AI.Interfaces;
using Menlo.AI.Proposals;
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

namespace Menlo.AI.Tests.Proposals;

/// <summary>
/// The proposal agent against a fake chat client that makes tool calls: which tools it is given, that they are refused
/// until the analysis is read, that it corrects itself from a refusal, and how the model gate, the timeout and the
/// iteration cap apply.
/// </summary>
public sealed class ProposalAgentTests
{
    private static readonly UserId Wilma = UserId.NewId();
    private static readonly UserId Pieter = UserId.NewId();
    private static readonly DateOnly June = new(2027, 6, 1);

    private const string Done = """{"summary":"Cut food from June."}""";

    // Ordered as the agent keys them: Salary is L1, Bond L2, Food L3
    private const string Bond = "L2";
    private const string Food = "L3";

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task TheAgentReadsTheAnalysisAndItsAcceptedCandidatesAreTheResult()
    {
        (ProposalAgentInput input, LineId food) = SetUp();
        FakeChat chat = new(
            Call("read_analysis", []),
            Call("cut_line", new() { ["line"] = Food, ["fromMonth"] = 6, ["amount"] = 1500m, ["reason"] = "Food runs over every winter." }),
            Say(Done));

        CSharpFunctionalExtensions.Result<IReadOnlyList<CheckedCandidate>, ModelPassError> result = await Agent(chat).ProposeAsync(input, Cancellation);

        result.IsSuccess.ShouldBeTrue();
        CheckedCandidate candidate = result.Value.ShouldHaveSingleItem();
        candidate.ShouldSatisfyAllConditions(
            c => c.Kind.ShouldBe(CandidateKind.Cut),
            c => c.Line.LineId.ShouldBe(food),
            c => c.Reason.ShouldBe("Food runs over every winter."),
            c => c.Steps.Single().Amount.Amount.ShouldBe(1500m),
            c => c.Nets.Single(n => n.Name == "Household").Planned[5].ShouldBe(-500m));
    }

    [Test]
    public async Task TheAnalysisToolAnswersWithTheBreakdownAndFindingsFromThisRun()
    {
        (ProposalAgentInput input, _) = SetUp();
        FakeChat chat = new(Call("read_analysis", []), Say(Done));

        await Agent(chat).ProposeAsync(input, Cancellation);

        JsonElement answer = JsonDocument.Parse(chat.ToolAnswers("read_analysis").Single()).RootElement;
        answer.GetProperty("status").GetString().ShouldBe("ok");
        answer.GetProperty("nets").EnumerateArray().Select(n => n.GetProperty("net").GetString()).ShouldBe(["Pieter", "Wilma", "Household"]);
        answer.GetProperty("nets").EnumerateArray().Single(n => n.GetProperty("net").GetString() == "Household")
            .GetProperty("firstNegativeMonth").GetInt32().ShouldBe(6);
        answer.GetProperty("negativeNets")[0].GetProperty("reason").GetString().ShouldBe("Food outruns the pay.");
        answer.GetProperty("causes")[0].GetProperty("line").GetString().ShouldBe(Food);
        answer.GetProperty("roomToCut")[0].GetProperty("name").GetString().ShouldBe("Food");
    }

    [Test]
    public async Task TheAgentIsGivenTheReadingAndProposalToolsTheInstructionsAndAShapedReplyWithThinkingOff()
    {
        (ProposalAgentInput input, _) = SetUp();
        FakeChat chat = new(Call("read_analysis", []), Say(Done));

        await Agent(chat).ProposeAsync(input, Cancellation);

        ChatOptions options = chat.Requests[0].Options.ShouldNotBeNull();
        string prompt = string.Concat(chat.Requests[0].Messages.Where(m => m.Role == ChatRole.User).Select(m => m.Text));
        ChatResponseFormatJson format = options.ResponseFormat.ShouldBeOfType<ChatResponseFormatJson>();

        options.Tools!.OfType<AIFunction>().Select(t => t.Name).ShouldBe(
            ["read_analysis", "line_payers", "follow_line", "cut_line", "pause_line", "change_payers", "move_money"]);
        (options.Instructions ?? string.Empty).ShouldContain("Call read_analysis first");
        prompt.ShouldContain("L3: Food (expense, variable, CAN BE CUT)");
        prompt.ShouldContain("- Pieter");
        format.SchemaName.ShouldBe(ProposalAgent.SchemaName);
        options.RawRepresentationFactory.ShouldNotBeNull();
    }

    [Test]
    public async Task AProposalBeforeTheAnalysisIsReadIsRefusedAndTheAgentCorrectsItself()
    {
        (ProposalAgentInput input, _) = SetUp();
        FakeChat chat = new(
            Call("cut_line", new() { ["line"] = Food, ["fromMonth"] = 6, ["amount"] = 1500m, ["reason"] = "Food runs over." }),
            Call("read_analysis", []),
            Call("cut_line", new() { ["line"] = Food, ["fromMonth"] = 6, ["amount"] = 1500m, ["reason"] = "Food runs over." }),
            Say(Done));

        CSharpFunctionalExtensions.Result<IReadOnlyList<CheckedCandidate>, ModelPassError> result = await Agent(chat).ProposeAsync(input, Cancellation);

        string[] answers = [.. chat.ToolAnswers("cut_line")];
        result.Value.ShouldHaveSingleItem();
        answers[0].ShouldContain("\"reason\":\"analysisNotRead\"");
        answers[0].ShouldContain("read_analysis");
        answers[1].ShouldContain("\"status\":\"accepted\"");
    }

    [Test]
    public async Task ARefusedCandidateIsCorrectedFromTheReasonItWasGiven()
    {
        (ProposalAgentInput input, LineId food) = SetUp();
        FakeChat chat = new(
            Call("read_analysis", []),
            Call("cut_line", new() { ["line"] = Bond, ["fromMonth"] = 6, ["amount"] = 6000m, ["reason"] = "The bond is large." }),
            Call("cut_line", new() { ["line"] = Food, ["fromMonth"] = 6, ["amount"] = 1500m, ["reason"] = "Food has room." }),
            Say(Done));

        CSharpFunctionalExtensions.Result<IReadOnlyList<CheckedCandidate>, ModelPassError> result = await Agent(chat).ProposeAsync(input, Cancellation);

        string[] answers = [.. chat.ToolAnswers("cut_line")];
        answers[0].ShouldContain("\"status\":\"refused\"");
        answers[0].ShouldContain("\"reason\":\"notMarkedCanBeCut\"");
        answers[1].ShouldContain("\"status\":\"accepted\"");
        result.Value.Single().Line.LineId.ShouldBe(food);
    }

    [Test]
    public async Task ASuggestionCanChangeSeveralLinesAndPayersAndCarriesItsReasons()
    {
        (ProposalAgentInput input, LineId food) = SetUp();
        FakeChat chat = new(
            Call("read_analysis", []),
            Call("move_money", new() { ["line"] = Food, ["fromMonth"] = 6, ["giver"] = "Pieter", ["taker"] = "Wilma", ["percent"] = 50, ["reason"] = "Wilma takes half." }),
            Call("line_payers", new() { ["line"] = Food }),
            Call("move_money", new() { ["line"] = Food, ["fromMonth"] = 6, ["giver"] = "Pieter", ["taker"] = "Wilma", ["percent"] = 50, ["reason"] = "Wilma takes half." }),
            Call("pause_line", new() { ["line"] = Food, ["fromMonth"] = 7, ["resumeMonth"] = 9, ["reason"] = "Pause food in winter." }),
            Say(Done));

        CSharpFunctionalExtensions.Result<IReadOnlyList<CheckedCandidate>, ModelPassError> result = await Agent(chat).ProposeAsync(input, Cancellation);

        string[] moves = [.. chat.ToolAnswers("move_money")];
        moves[0].ShouldContain("\"reason\":\"payersNotLookedUp\"");
        moves[1].ShouldContain("\"status\":\"accepted\"");
        result.Value.Select(c => c.Kind).ShouldBe([CandidateKind.MoveMoney, CandidateKind.Pause]);
        result.Value.Select(c => c.Reason).ShouldBe(["Wilma takes half.", "Pause food in winter."]);
        result.Value[0].PayersAfter!.Select(p => (p.Name, p.Percent)).ShouldBe([("Pieter", 50), ("Wilma", 50)], ignoreOrder: true);
        result.Value.All(c => c.Line.LineId == food).ShouldBeTrue();
    }

    [Test]
    public async Task AnAgentWithNothingToSuggestGivesNoCandidates()
    {
        (ProposalAgentInput input, _) = SetUp();
        FakeChat chat = new(Call("read_analysis", []), Say("""{"summary":"Nothing needs changing."}"""));

        CSharpFunctionalExtensions.Result<IReadOnlyList<CheckedCandidate>, ModelPassError> result = await Agent(chat).ProposeAsync(input, Cancellation);

        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBeEmpty();
    }

    [Test]
    public async Task AnAnswerWithoutTheAnalysisHavingBeenReadFailsThePass()
    {
        (ProposalAgentInput input, _) = SetUp();
        FakeChat chat = new(Say(Done));

        CSharpFunctionalExtensions.Result<IReadOnlyList<CheckedCandidate>, ModelPassError> result = await Agent(chat).ProposeAsync(input, Cancellation);

        result.Error.Failure.ShouldBe(ModelPassFailure.Invalid);
    }

    [Test]
    [Arguments("Food is too high.")]
    [Arguments("""{"other":"x"}""")]
    [Arguments("""{"summary":""}""")]
    [Arguments("")]
    public async Task AnAnswerNotInTheShapeAskedForFailsThePass(string reply)
    {
        (ProposalAgentInput input, _) = SetUp();
        FakeChat chat = new(Call("read_analysis", []), Say(reply));

        CSharpFunctionalExtensions.Result<IReadOnlyList<CheckedCandidate>, ModelPassError> result = await Agent(chat).ProposeAsync(input, Cancellation);

        result.Error.Failure.ShouldBe(ModelPassFailure.Invalid);
    }

    [Test]
    public async Task AModelThatDoesNotAnswerFailsThePassAsUnavailable()
    {
        (ProposalAgentInput input, _) = SetUp();
        FakeChat chat = new(_ => Task.FromException<ChatResponse>(new HttpRequestException("refused")));

        CSharpFunctionalExtensions.Result<IReadOnlyList<CheckedCandidate>, ModelPassError> result = await Agent(chat).ProposeAsync(input, Cancellation);

        result.Error.Failure.ShouldBe(ModelPassFailure.Unavailable);
    }

    [Test]
    public async Task ARunThatTakesLongerThanTheTimeoutFailsThePassAsTimedOut()
    {
        (ProposalAgentInput input, _) = SetUp();
        FakeChat chat = new(async token =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return new ChatResponse();
        });

        CSharpFunctionalExtensions.Result<IReadOnlyList<CheckedCandidate>, ModelPassError> result = await Agent(chat, new AiSettings { ProposalTimeout = TimeSpan.FromMilliseconds(100) }).ProposeAsync(input, Cancellation);

        result.Error.Failure.ShouldBe(ModelPassFailure.TimedOut);
    }

    [Test]
    public async Task TheRunEntersTheGateOnceHoldsItThroughoutAndTheTimeoutStartsOnlyOnceItIsThrough()
    {
        (ProposalAgentInput input, _) = SetUp();
        ModelGate gate = new();
        FakeChat chat = new(Call("read_analysis", []), Say(Done));
        IDisposable other = await gate.EnterAsync(Cancellation);

        Task<CSharpFunctionalExtensions.Result<IReadOnlyList<CheckedCandidate>, ModelPassError>> run =
            Agent(chat, new AiSettings { ProposalTimeout = TimeSpan.FromMilliseconds(300) }, gate).ProposeAsync(input, Cancellation);
        await Task.Delay(TimeSpan.FromMilliseconds(600), Cancellation);
        bool askedWhileWaiting = chat.Requests.Count > 0;
        other.Dispose();
        CSharpFunctionalExtensions.Result<IReadOnlyList<CheckedCandidate>, ModelPassError> result = await run.WaitAsync(TimeSpan.FromSeconds(10), Cancellation);

        askedWhileWaiting.ShouldBeFalse();
        result.IsSuccess.ShouldBeTrue();
        gate.EnterAsync(Cancellation).IsCompleted.ShouldBeTrue();
    }

    [Test]
    public async Task ARunThatKeepsCallingToolsStopsAtTheIterationCap()
    {
        (ProposalAgentInput input, _) = SetUp();
        FakeChat chat = new(_ => Call("read_analysis", [])(CancellationToken.None));

        CSharpFunctionalExtensions.Result<IReadOnlyList<CheckedCandidate>, ModelPassError> result = await Agent(chat, new AiSettings { ProposalMaxIterations = 3 }).ProposeAsync(input, Cancellation);

        chat.Requests.Count.ShouldBeLessThanOrEqualTo(4);
        result.IsFailure.ShouldBeTrue();
    }

    private static Step Call(string tool, Dictionary<string, object?> arguments) =>
        _ => Task.FromResult(new ChatResponse(new ChatMessage(
            ChatRole.Assistant, [new FunctionCallContent(Guid.NewGuid().ToString("N"), tool, arguments)])));

    private static Step Say(string text) => _ => Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, text)));

    private static ProposalAgent Agent(IChatClient chat, AiSettings? settings = null, IModelGate? gate = null) =>
        new(chat, gate ?? new ModelGate(), Options.Create(settings ?? new AiSettings()), NullLogger<ProposalAgent>.Instance);

    private static (ProposalAgentInput, LineId Food) SetUp()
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

        Dictionary<UserId, string> members = new() { [Wilma] = "Wilma", [Pieter] = "Pieter" };
        YearAnalysisInput year = new(budget, June, Actuals.None, MemberActuals.None, members, new Dictionary<LineId, LineHistory>(), []);
        YearAnalysis analysis = new(
            YearNets.Read(budget, June, MemberActuals.None, members),
            [new NegativeNet("Household", 6, "Food outruns the pay.")],
            [new LineNote(food.Id, "Food runs over every winter.")],
            [new LineNote(food.Id, "Food is the only line that can be cut.")]);

        return (new ProposalAgentInput(year, analysis), food.Id);
    }

    private delegate Task<ChatResponse> Step(CancellationToken cancellationToken);

    private sealed record Request(IReadOnlyList<ChatMessage> Messages, ChatOptions? Options);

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
