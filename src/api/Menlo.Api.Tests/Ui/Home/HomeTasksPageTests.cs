using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Receipts;
using Menlo.Api.Statements;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Receipts;
using Menlo.Application.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.Concurrent;
using System.Data.Common;

namespace Menlo.Api.Tests.Ui.Home;

/// <summary>
/// The receipts and statements to deal with on Home, against a real PostgreSQL database. Today is 15 July.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel(["Receipts", "Statements"])]
public sealed class HomeTasksPageTests(PostgresApiFixture fixture) : TestFixture
{
    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task OnlyReceiptsAMemberCanCheckAreListedByTheDateReadOrTheDayTaken()
    {
        await using Household home = await StartAsync();
        int year = home.Year;
        Guid read = await home.ToDo.AddReceiptAsync(taken: new(year, 7, 14), read: new(year, 5, 31));
        Guid noDate = await home.ToDo.AddReceiptAsync(taken: new(year, 6, 2));

        // Just after midnight on 1 July in South Africa
        Guid unreadable = await home.ToDo.AddUnreadableReceiptAsync(new DateTimeOffset(year, 6, 30, 22, 30, 0, TimeSpan.Zero));
        await home.ToDo.AddReceiptsBeingReadAsync(new(year, 5, 1));

        IReadOnlyList<ReceiptToCheck> receipts = await home.WithAsync<ReceiptHandlers, IReadOnlyList<ReceiptToCheck>>(handlers => handlers.ListToCheckAsync(Cancellation));

        receipts.ShouldBe(
            [new(read, year, new(year, 5, 31)), new(noDate, year, new(year, 6, 2)), new(unreadable, year, new(year, 7, 1))],
            ignoreOrder: true);
    }

    [Test]
    public async Task OnlyStatementsWithRowsToDecideAreListedByTheirLastDayOrTheDayUploaded()
    {
        await using Household home = await StartAsync();
        int year = home.Year;
        Guid known = await home.ToDo.AddStatementAsync(uploaded: new(year, 7, 2), lastDay: new(year, 6, 30), rows: 6);
        Guid notKnown = await home.ToDo.AddStatementAsync(uploaded: new(year, 7, 3), lastDay: null);
        await home.ToDo.AddStatementAsync(uploaded: new(year, 7, 4), lastDay: new(year, 5, 31), finished: true);

        IReadOnlyList<UnfinishedStatement> statements = await home.WithAsync<StatementHandlers, IReadOnlyList<UnfinishedStatement>>(handlers => handlers.ListUnfinishedAsync(Cancellation));

        statements.Select(statement => (statement.Id, statement.Day, statement.RowsToDecide)).ShouldBe(
            [(known, new(year, 6, 30), 6), (notKnown, new(year, 7, 3), 1)]);
    }

    [Test]
    public async Task TasksAreWorstFirstWhicheverViewIsChosen()
    {
        await using Household home = await StartAsync();
        int year = home.Year;
        Guid statement = await home.ToDo.AddStatementAsync(uploaded: new(year, 7, 2), lastDay: new(year, 6, 30), rows: 6);
        await home.ToDo.AddReceiptAsync(new(year, 7, 14));
        await home.ToDo.AddReceiptAsync(new(year, 7, 13));
        Guid old = await home.ToDo.AddReceiptAsync(new(year - 1, 12, 14));

        IHtmlDocument all = await home.PageAsync("/?all=true");
        IHtmlDocument ben = await home.PageAsync($"/?view={home.Month.Ben}&task=2");

        ItShouldListEveryTaskWithItsButton();
        ItShouldOpenTheSameTasksInAMembersView();
        ItShouldKeepTheStateInEveryLink();
        await ItShouldOpenTheNearestTask();

        void ItShouldListEveryTaskWithItsButton()
        {
            all.ByTestId("mnl-task-panel-title").TextContent.ShouldBe("1 problem to deal with");
            all.QuerySelectorAll("[data-testid='mnl-task-panel-row']").Select(row => (row.QuerySelector("h3")!.TextContent, ActionOf(row))).ShouldBe(
            [
                ("A receipt from December is still unchecked", ("Check", $"/receipts/{year - 1}/{old}")),
                ("Finish June's statement", ("Finish", $"/statements/{statement}")),
                ("2 receipts to check", ("Check", "/receipts"))
            ]);
        }

        void ItShouldOpenTheSameTasksInAMembersView()
        {
            ben.ByTestId("home-view-current").TextContent.ShouldBe("Ben");
            ben.ByTestId("mnl-task-panel-count").TextContent.ShouldBe("2 of 3");
            ben.ByTestId("mnl-task-panel-open").QuerySelector("h3")!.TextContent.ShouldBe("Finish June's statement");
            ben.ByTestId("mnl-task-panel-open").QuerySelector("p")!.TextContent.ShouldBe("Anna, credit card: 6 rows aren't in the figures yet.");
        }

        void ItShouldKeepTheStateInEveryLink()
        {
            string view = $"/?view={home.Month.Ben}";
            ben.ByTestId("mnl-task-panel-next").GetAttribute("href").ShouldBe($"{view}&task=3");
            ben.ByTestId("mnl-task-panel-switch").GetAttribute("href").ShouldBe($"{view}&task=2&all=true");
            ben.ByTestId("mnl-task-panel-switch").GetAttribute("hx-target").ShouldBe("#home-region");
            ben.QuerySelectorAll("[data-testid='home-view']")[0].GetAttribute("href").ShouldBe("/?task=2");
            all.ByTestId("mnl-task-panel-switch").GetAttribute("href").ShouldBe("/");
        }

        async Task ItShouldOpenTheNearestTask()
        {
            (await home.PageAsync("/?task=0")).ByTestId("mnl-task-panel-count").TextContent.ShouldBe("1 of 3");
            (await home.PageAsync("/?task=99")).ByTestId("mnl-task-panel-count").TextContent.ShouldBe("3 of 3");
        }

        static (string Label, string? Url) ActionOf(IElement row)
        {
            IElement action = row.ByTestId("home-task-action");
            return (action.TextContent.Trim(), action.GetAttribute("href"));
        }
    }

    [Test]
    public async Task WithNothingToDoHomeSaysSo()
    {
        await using Household home = await StartAsync();

        IHtmlDocument document = await home.PageAsync("/?task=4&all=true");

        document.ByTestId("mnl-task-panel-title").TextContent.ShouldBe("Nothing needs your attention");
        document.ByTestId("mnl-task-panel-done").TextContent.Trim().ShouldBe("You're up to date.");
        document.FindByTestId("home-task-action").ShouldBeNull();
    }

    [Test]
    public async Task WithoutABudgetThereAreNoTasks()
    {
        int year = TestYears.Next();
        await using PostgresTestWebApplicationFactory factory = ReceiptHosts.Create(fixture, MidJuly(year));
        using HttpClient client = factory.CreateClient();

        IHtmlDocument document = await (await client.GetAsync("/", Cancellation)).DocumentAsync();

        document.ByTestId("home-create-budget").ShouldNotBeNull();
        document.FindByTestId("home-tasks").ShouldBeNull();
    }

    [Test]
    public async Task OpeningHomeReadsNoPhotos()
    {
        CommandLog log = new();
        await using Household home = await StartAsync(services => services.ConfigureDbContext<MenloDbContext>(options => options.AddInterceptors(log)));
        await home.ToDo.AddReceiptAsync(new(home.Year, 7, 14));
        log.Commands.Clear();

        (await home.PageAsync("/")).ByTestId("home-task-action").TextContent.Trim().ShouldBe("Check");

        log.Commands.ShouldContain(command => command.Contains("financial.receipts", StringComparison.Ordinal));
        log.Commands.ShouldNotContain(command => command.Contains("receipt_photos", StringComparison.Ordinal));
    }

    private static DateTimeOffset MidJuly(int year) => new(year, 7, 15, 10, 0, 0, TimeSpan.Zero);

    private async Task<Household> StartAsync(Action<IServiceCollection>? configureServices = null)
    {
        int year = TestYears.NextWithTheYearsAround();
        PostgresTestWebApplicationFactory factory = ReceiptHosts.Create(fixture, MidJuly(year), configureServices: configureServices);
        HomeMonth month = await HomeMonth.CreateAsync(factory.Services, year, 7);
        return new Household(factory, year, month);
    }

    private sealed class Household(PostgresTestWebApplicationFactory factory, int year, HomeMonth month) : IAsyncDisposable
    {
        private readonly HttpClient _client = factory.CreateClient();

        public int Year => year;

        public HomeMonth Month => month;

        public HomeToDo ToDo { get; } = new(factory.Services, month.Anna);

        public async Task<IHtmlDocument> PageAsync(string url) => await (await _client.GetAsync(url, Cancellation)).DocumentAsync();

        public async Task<TResult> WithAsync<THandlers, TResult>(Func<THandlers, Task<TResult>> act)
            where THandlers : notnull
        {
            using IServiceScope scope = factory.Services.CreateScope();
            return await act(scope.ServiceProvider.GetRequiredService<THandlers>());
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await factory.DisposeAsync();
        }
    }

    private sealed class CommandLog : DbCommandInterceptor
    {
        public ConcurrentBag<string> Commands { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
