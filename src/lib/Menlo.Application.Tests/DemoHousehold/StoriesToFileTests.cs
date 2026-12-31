using Menlo.AI.Extensions;
using Menlo.AI.Interfaces;
using Menlo.Application.Common;
using Menlo.Application.Tests.Fixtures;
using Menlo.DemoHousehold;
using Menlo.Lib.Insights;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using System.ClientModel.Primitives;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Application.Tests.DemoHousehold;

/// <summary>
/// Writing the stories of the made-up household to a file, with a stand-in for the model server.
/// </summary>
[ClassDataSource<PersistenceFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel("DemoDatabase")]
public sealed class StoriesToFileTests(PersistenceFixture fixture)
{
    private const int Year = 2028;

    private readonly string _file = Path.Join(Path.GetTempPath(), $"{Guid.NewGuid()}.jsonl");

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [After(Test)]
    public void RemoveTheFile() => File.Delete(_file);

    [Test]
    public async Task EachStoryIsSavedWithItsFactsItsTextAndTheResultOfTheCheck()
    {
        using Model model = new() { Answers = call => call.IsSecondTry ? Text("It is so.") : Text("It cost R 123 456 789.") };
        await using ServiceProvider services = await FilledAsync(model);

        await WriteAsync(services, times: 1);

        IReadOnlyList<StoryLine> lines = await StoriesToFile.ReadAsync(_file, Cancellation);
        StoryLine groceries = lines.Where(line => line.Story == "Food").ShouldHaveSingleItem();
        groceries.Year.ShouldBe(Year);
        groceries.Round.ShouldBe(1);
        groceries.Facts.ShouldContain("Groceries and Take-aways are 2 things in the category Food.");
        groceries.Tries.Count.ShouldBe(2);
        groceries.Tries[0].Text.ShouldNotBeNull().Sentence.ShouldBe("It cost R 123 456 789.");
        groceries.Tries[0].Refusal.ShouldNotBeNull().Reason.ShouldBe(StoryRefusalReason.Figure);
        groceries.Tries[1].Text.ShouldNotBeNull().Sentence.ShouldBe("It is so.");
        groceries.Tries[1].Refusal.ShouldBeNull();
        lines.Where(line => line.Story == StoryLine.Noticed).ShouldHaveSingleItem().Facts.ShouldContain(fact => fact.StartsWith("F1: "));
    }

    [Test]
    public async Task ItGoesOnWhereItStoppedAndWritesNoTextTwice()
    {
        using Model model = new() { Answers = _ => Text("It is so.") };
        await using ServiceProvider services = await FilledAsync(model);
        model.StopsAfter = 3;

        await Should.ThrowAsync<Exception>(() => WriteAsync(services, times: 2));
        (await StoriesToFile.ReadAsync(_file, Cancellation)).Count.ShouldBe(3);
        await File.AppendAllTextAsync(_file, "{ \"hash\": \"cut o", Cancellation);

        model.StopsAfter = null;
        await WriteAsync(services, times: 2);
        int calls = model.Calls;
        await WriteAsync(services, times: 2);

        IReadOnlyList<StoryLine> lines = await StoriesToFile.ReadAsync(_file, Cancellation);
        lines.Select(line => (line.Hash, line.Round)).ShouldBeUnique();
        lines.Count(line => line.Round == 2).ShouldBe(lines.Count(line => line.Round == 1));
        calls.ShouldBe(lines.Count);
        model.Calls.ShouldBe(calls);
    }

    private async Task WriteAsync(IServiceProvider services, int times)
    {
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<StoriesToFile>().WriteAsync(_file, times, Year, Cancellation);
    }

    private async Task<ServiceProvider> FilledAsync(Model model)
    {
        HostApplicationBuilder builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = Environments.Development });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:menlo"] = fixture.ConnectionStringOf(DemoDatabase.Name),
            ["Menlo:AI:Endpoint"] = "http://llama.test/v1"
        });
        builder.AddMenloApplication();
        builder.AddMenloAi();
        builder.Services.AddScoped<DemoDatabase>();
        builder.Services.AddScoped<StoriesToFile>();
        builder.Services.AddSingleton<PipelineTransport>(new HttpClientPipelineTransport(new HttpClient(model, disposeHandler: false)));
        builder.Services.Replace(ServiceDescriptor.Singleton<TimeProvider>(
            new FakeTimeProvider(new DateTimeOffset(MadeUpHousehold.TestDate, new TimeOnly(10, 0), TimeSpan.Zero))));

        ServiceProvider services = builder.Services.BuildServiceProvider();
        await using AsyncServiceScope scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<DemoDatabase>().FillAsync(
            MadeUpHousehold.Tuning(MadeUpHousehold.TestDate), Environments.Development, Cancellation);
        return services;
    }

    private static string Text(string sentence) =>
        JsonSerializer.Serialize(new { title = "This is worth a look", sentence, meaning = "It changes what is left.", possible_causes = Array.Empty<string>(), consider = Array.Empty<string>() });

    private sealed class Model : HttpMessageHandler
    {
        public required Func<Call, string> Answers { get; init; }

        public int? StopsAfter { get; set; }

        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Calls >= StopsAfter)
            {
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            }

            Calls++;
            string body = await request.Content!.ReadAsStringAsync(cancellationToken);
            using JsonDocument asked = JsonDocument.Parse(body);
            string content = body.Contains("insights_noticed", StringComparison.Ordinal)
                ? """{ "stories": [] }"""
                : Answers(new Call(asked.RootElement.GetProperty("messages").GetArrayLength() > 1));

            return new HttpResponseMessage
            {
                Content = JsonContent.Create(new
                {
                    id = "1",
                    @object = "chat.completion",
                    created = 0,
                    model = "stub",
                    choices = new[] { new { index = 0, finish_reason = "stop", message = new { role = "assistant", content } } }
                })
            };
        }
    }

    private sealed record Call(bool IsSecondTry);
}
