using Menlo.Api.Budget;
using Menlo.Api.Features;
using Menlo.Api.Ui.Shared;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Text;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// What a change that lost a race with someone else's change to the same budget is answered with: 409 from the JSON
/// API, and a toast from a form on the budget page. Either way nothing is tried again.
/// </summary>
public sealed class BudgetConflictHandlingTests
{
    [Test]
    public async Task ARequestToTheJsonApiLosesTheRace()
    {
        DefaultHttpContext context = NewContext(htmx: false, onBudgetEndpoint: true);

        await RunAsync(context, () => throw new DbUpdateConcurrencyException("The budget moved"));
        string body = ReadBody(context);

        ItShouldAnswerConflict();
        ItShouldSayWhy();

        void ItShouldAnswerConflict() => context.Response.StatusCode.ShouldBe(StatusCodes.Status409Conflict);

        void ItShouldSayWhy() => body.ShouldContain("Budget.Changed");
    }

    [Test]
    public async Task AFormOnTheBudgetPageLosesTheRace()
    {
        DefaultHttpContext context = NewContext(htmx: true, onBudgetEndpoint: true);

        await RunAsync(context, () => throw new DbUpdateConcurrencyException("The budget moved"));
        string trigger = context.Response.Headers["HX-Trigger"].ToString();

        ItShouldSwapNothing();
        ItShouldToastWhatHappened();
        ItShouldLeaveThePanelOpen();
        ItShouldReloadTheBudget();

        void ItShouldSwapNothing() => context.Response.StatusCode.ShouldBe(StatusCodes.Status204NoContent);

        void ItShouldToastWhatHappened() => trigger.ShouldContain("Someone else changed the budget. Reload to see their change.");

        void ItShouldLeaveThePanelOpen() => trigger.ShouldNotContain("close");

        void ItShouldReloadTheBudget() => trigger.ShouldContain("budget-changed");
    }

    [Test]
    public async Task ARequestFailsForAnotherReason()
    {
        DefaultHttpContext context = NewContext(htmx: false, onBudgetEndpoint: true);

        Exception? thrown = await FailureOfAsync(context, () => throw new InvalidOperationException("Something else"));

        ItShouldNotHideIt();

        void ItShouldNotHideIt() => thrown.ShouldBeOfType<InvalidOperationException>();
    }

    [Test]
    public async Task ARaceIsLostOnAnEndpointThatIsNotTheBudget()
    {
        DefaultHttpContext context = NewContext(htmx: false, onBudgetEndpoint: false);

        Exception? thrown = await FailureOfAsync(context, () => throw new DbUpdateConcurrencyException("Not the budget"));

        ItShouldNotHideIt();

        void ItShouldNotHideIt() => thrown.ShouldBeOfType<DbUpdateConcurrencyException>();
    }

    [Test]
    public async Task ARaceIsLostAfterTheAnswerHasStarted()
    {
        DefaultHttpContext context = NewContext(htmx: false, onBudgetEndpoint: true);
        context.Features.Set<Microsoft.AspNetCore.Http.Features.IHttpResponseFeature>(new StartedResponseFeature());

        Exception? thrown = await FailureOfAsync(context, () => throw new DbUpdateConcurrencyException("Too late"));

        ItShouldNotHideIt();

        void ItShouldNotHideIt() => thrown.ShouldBeOfType<DbUpdateConcurrencyException>();
    }

    [Test]
    public async Task ARequestSucceeds()
    {
        DefaultHttpContext context = NewContext(htmx: false, onBudgetEndpoint: true);

        await RunAsync(context, () => context.Response.StatusCode = StatusCodes.Status200OK);

        ItShouldBeLeftAlone();

        void ItShouldBeLeftAlone() => context.Response.StatusCode.ShouldBe(StatusCodes.Status200OK);
    }

    private static async Task<Exception?> FailureOfAsync(DefaultHttpContext context, Action endpoint)
    {
        try
        {
            await RunAsync(context, endpoint);
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private static Task RunAsync(DefaultHttpContext context, Action endpoint)
    {
        ApplicationBuilder app = new(context.RequestServices);
        app.UseMenloBudgetConflicts();
        app.Run(_ =>
        {
            endpoint();
            return Task.CompletedTask;
        });
        RequestDelegate pipeline = app.Build();

        return pipeline(context);
    }

    private static DefaultHttpContext NewContext(bool htmx, bool onBudgetEndpoint)
    {
        DefaultHttpContext context = new();
        context.Response.Body = new MemoryStream();
        context.RequestServices = new ServiceCollection()
            .AddLogging()
            .AddProblemDetails()
            .BuildServiceProvider();
        context.SetEndpoint(new Endpoint(
            null,
            new EndpointMetadataCollection(new RequiresFeatureMetadata(onBudgetEndpoint ? "Features:Budget" : "Features:Receipts")),
            "test"));
        if (htmx)
        {
            context.Request.Headers["HX-Request"] = "true";
        }

        return context;
    }

    private static string ReadBody(DefaultHttpContext context)
    {
        context.Response.Body.Position = 0;
        using StreamReader reader = new(context.Response.Body, Encoding.UTF8, leaveOpen: true);
        return reader.ReadToEnd();
    }

    private sealed class StartedResponseFeature : Microsoft.AspNetCore.Http.Features.IHttpResponseFeature
    {
        public int StatusCode { get; set; } = StatusCodes.Status200OK;

        public string? ReasonPhrase { get; set; }

        public IHeaderDictionary Headers { get; set; } = new HeaderDictionary();

        public Stream Body { get; set; } = new MemoryStream();

        public bool HasStarted => true;

        public void OnStarting(Func<object, Task> callback, object state)
        {
        }

        public void OnCompleted(Func<object, Task> callback, object state)
        {
        }
    }
}
