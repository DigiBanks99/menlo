using AngleSharp.Html.Dom;
using Menlo.Api.Tests.Receipts;
using Menlo.Api.Tests.Ui;
using Microsoft.Extensions.DependencyInjection;

namespace Menlo.Api.Tests.Fixtures;

/// <summary>
/// A household in the middle of July for the tests of Home's page: the host, a client of it, and what sets up the month
/// and the things to do. Tests that use it start from a host that empties the receipts and statements, and run one at a time.
/// </summary>
internal sealed class HomeHousehold(PostgresTestWebApplicationFactory factory, HttpClient client, int year, HomeMonth month) : IAsyncDisposable
{
    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    public HttpClient Client => client;

    public int Year => year;

    public HomeMonth Month => month;

    public HomeToDo ToDo { get; } = new(factory.Services, month.Anna);

    public static DateTimeOffset MidJuly(int year) => new(year, 7, 15, 10, 0, 0, TimeSpan.Zero);

    public static async Task<HomeHousehold> StartAsync(PostgresApiFixture fixture, Action<IServiceCollection>? configureServices = null)
    {
        int year = TestYears.NextWithTheYearsAround();
        PostgresTestWebApplicationFactory factory = ReceiptHosts.Create(fixture, MidJuly(year), configureServices: configureServices);
        HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        return new HomeHousehold(factory, client, year, await HomeMonth.CreateAsync(factory.Services, year, 7));
    }

    public async Task<IHtmlDocument> PageAsync(string url) => await (await Client.GetAsync(url, Cancellation)).DocumentAsync();

    public async Task<TResult> WithAsync<THandlers, TResult>(Func<THandlers, Task<TResult>> act)
        where THandlers : notnull
    {
        using IServiceScope scope = factory.Services.CreateScope();
        return await act(scope.ServiceProvider.GetRequiredService<THandlers>());
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await factory.DisposeAsync();
    }
}
