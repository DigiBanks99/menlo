using Menlo.AI.Extensions;
using Menlo.AI.Interfaces;
using Menlo.AI.Services;
using Menlo.Lib.Insights;
using Menlo.Lib.Insights.Enums;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.ClientModel.Primitives;
using System.Net;
using System.Text.Json.Nodes;

namespace Menlo.AI.Tests.Services;

public sealed class StoryWriterTests
{
    private const string Good = """
        { "title": "bread costs more.", "sentence": "It went from\n R 20 to R 25.", "meaning": "It is a little more.",
          "possible_causes": ["Flour may cost more"], "consider": ["Baking it"] }
        """;

    private static readonly StoryFacts Bread = new(["Bread rose from R\u00a020 to R\u00a025."], ["Bread"], []);
    private static readonly StoryFacts Year = new(["The year is 2028."], [], []);

    private readonly StubLlamaServer _llama = new() { Reply = Good };

    [Test]
    public async Task AStoryIsWrittenFromItsFactsAlone()
    {
        WrittenText? text = await WithWriterAsync(writer => writer.WriteAsync(Bread, null));

        text.ShouldNotBeNull();
        text.Title.ShouldBe("Bread costs more");
        text.Sentence.ShouldBe("It went from R 20 to R 25.");
        text.Meaning.ShouldBe("It is a little more.");
        text.PossibleCauses.ShouldBe(["Flour may cost more"]);
        text.Options.ShouldBe(["Baking it"]);

        JsonObject body = _llama.Requests.Single().Body;
        Messages(body).ShouldBe([$"{StoryWriter.StoryPrompt}\nNow write the story of these facts.\nFacts:\n- Bread rose from R 20 to R 25.\n"]);
        body["response_format"]!["json_schema"]!["name"]!.GetValue<string>().ShouldBe(StoryWriter.StorySchema);
        body["temperature"]!.GetValue<float>().ShouldBe(0.3f);
        body["tools"].ShouldBeNull();
    }

    [Test]
    public async Task TheModelNeverThinksAboutAStory()
    {
        await WithWriterAsync(writer => writer.WriteAsync(Bread, null), new() { ["Menlo:AI:EnableThinking"] = "true" });

        _llama.Requests.Single().Body["chat_template_kwargs"]!["enable_thinking"]!.GetValue<bool>().ShouldBeFalse();
    }

    [Test]
    public async Task ASecondTryGetsTheRefusedTextAndTheReason()
    {
        WrittenText before = new("Bread is up", "It is up R 9.", "It is more.", ["Flour"], ["Baking"]);
        StoryRefusal refusal = new(StoryRefusalReason.Figure, "\"R 9\" isn't a figure of the facts.");

        await WithWriterAsync(writer => writer.WriteAsync(Bread, new RefusedText(before, refusal)));
        await WithWriterAsync(writer => writer.WriteAsync(Bread, new RefusedText(null, refusal)));

        string[] withText = Messages(_llama.Requests[0].Body);
        withText.Length.ShouldBe(3);
        withText[1].ShouldContain("It is up R 9.");
        withText[2].ShouldStartWith("That can't be used. \"R 9\" isn't a figure of the facts.");
        Messages(_llama.Requests[1].Body).Length.ShouldBe(2);
    }

    [Test]
    [Arguments("Sorry, I cannot do that.")]
    [Arguments("[]")]
    [Arguments("")]
    [Arguments("""{ "title": "Bread", "sentence": "It is up.", "meaning": "More.", "possible_causes": [] }""")]
    [Arguments("""{ "title": 1, "sentence": "It is up.", "meaning": "More.", "possible_causes": [], "consider": [] }""")]
    [Arguments("""{ "title": "Bread", "sentence": "It is up.", "meaning": "More.", "possible_causes": [1], "consider": [] }""")]
    public async Task AReplyThatIsNoStoryIsNothing(string reply)
    {
        _llama.Reply = reply;

        (await WithWriterAsync(writer => writer.WriteAsync(Bread, null))).ShouldBeNull();
        (await WithWriterAsync(writer => writer.NoticeAsync([Fact("F1", Bread)], Year))).ShouldBeNull();
    }

    [Test]
    public async Task WhatItNoticesNamesTheFactsItUses()
    {
        _llama.Reply = $$"""{ "stories": [ { "facts": ["F1", "F2"], {{Good.Trim()[1..]}} ] }""";
        NoticedFact[] facts = [Fact("F1", Bread), Fact("F2", new StoryFacts(["Pay fell.", "It fell in May."], [], []))];

        IReadOnlyList<WrittenText>? noticed = await WithWriterAsync(writer => writer.NoticeAsync(facts, Year));

        noticed.ShouldNotBeNull().ShouldHaveSingleItem().UsedFacts.ShouldBe(["F1", "F2"]);
        JsonObject body = _llama.Requests.Single().Body;
        Messages(body).Single().ShouldEndWith(
            "\nThe year:\n- The year is 2028.\n\nFacts:\nF1: Bread rose from R 20 to R 25.\nF2: Pay fell. It fell in May.\n");
        body["response_format"]!["json_schema"]!["schema"]!["properties"]!["stories"]!["items"]!["properties"]!["facts"]!["items"]!["enum"]!
            .AsArray().Select(key => key!.GetValue<string>()).ShouldBe(["F1", "F2"]);
    }

    [Test]
    public async Task NothingNoticedIsAnAnswerToo()
    {
        _llama.Reply = """{ "stories": [] }""";

        (await WithWriterAsync(writer => writer.NoticeAsync([Fact("F1", Bread)], Year))).ShouldNotBeNull().ShouldBeEmpty();
    }

    [Test]
    public async Task AModelThatIsDownIsAnErrorAfterOneCall()
    {
        _llama.FailWith = HttpStatusCode.ServiceUnavailable;

        (await Catch.ExceptionAsync(() => WithWriterAsync(writer => writer.WriteAsync(Bread, null)))).ShouldNotBeNull();
        _llama.Requests.Count.ShouldBe(1);
    }

    [Test]
    public async Task AModelThatTakesTooLongIsATimeoutAndGivesTheGateBack()
    {
        using IHost host = BuildHost(new NeverAnswers(), new() { ["Menlo:AI:StoryTimeout"] = "00:00:00.050" });
        using IServiceScope scope = host.Services.CreateScope();
        IStoryWriter writer = scope.ServiceProvider.GetRequiredService<IStoryWriter>();

        (await Catch.ExceptionAsync(() => writer.WriteAsync(Bread, null))).ShouldBeOfType<TimeoutException>();
        (await Catch.ExceptionAsync(() => writer.WriteAsync(Bread, null))).ShouldBeOfType<TimeoutException>();
    }

    [Test]
    public async Task TheAuthorIsTheModelAndThePrompt()
    {
        StoryAuthor author = await WithWriterAsync(writer => Task.FromResult(writer.Author), new() { ["Menlo:AI:ChatModel"] = "household" });

        author.ShouldBe(new StoryAuthor("household", StoryWriter.PromptVersion));
    }

    private static NoticedFact Fact(string key, StoryFacts facts)
    {
        Finding finding = new(InsightKind.Climbing, new AllCosts(), 0m, null, new Dictionary<FactName, decimal>());
        return new NoticedFact(key, new Story(key, StoryTab.WorthThinkingAbout, 0m, [finding], new StoryText("Bread", "It rose.", [], null, [])), finding, facts);
    }

    private static string[] Messages(JsonObject body) => [.. body["messages"]!.AsArray().Select(message => message!["content"]!.GetValue<string>())];

    private async Task<TResult> WithWriterAsync<TResult>(Func<IStoryWriter, Task<TResult>> act, Dictionary<string, string?>? settings = null)
    {
        using IHost host = BuildHost(_llama, settings ?? []);
        using IServiceScope scope = host.Services.CreateScope();
        return await act(scope.ServiceProvider.GetRequiredService<IStoryWriter>());
    }

    private static IHost BuildHost(HttpMessageHandler llama, Dictionary<string, string?> settings)
    {
        HostApplicationBuilder builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>(settings) { ["Menlo:AI:Endpoint"] = "http://llama.test/v1" });
        builder.AddMenloAi();
        builder.Services.AddSingleton<PipelineTransport>(new HttpClientPipelineTransport(new HttpClient(llama, disposeHandler: false)));
        return builder.Build();
    }

    private sealed class NeverAnswers : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return new HttpResponseMessage();
        }
    }
}
