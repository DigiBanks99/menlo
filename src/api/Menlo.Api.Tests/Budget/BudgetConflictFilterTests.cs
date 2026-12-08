using Menlo.Api.Budget;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Text;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Tests.Budget;

/// <summary>
/// What a change that lost a race with someone else's change to the same budget is answered with: 409 from the JSON
/// API, and a toast from a form on the budget page. Either way nothing is tried again.
/// </summary>
public sealed class BudgetConflictFilterTests
{
    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task ARequestToTheJsonApiLosesTheRace()
    {
        DefaultHttpContext context = NewContext(htmx: false);

        IResult? answer = await RunAsync(context, () => throw new DbUpdateConcurrencyException("The budget moved"));
        await answer!.ExecuteAsync(context);
        string body = ReadBody(context);

        ItShouldAnswerConflict();
        ItShouldSayWhy();

        void ItShouldAnswerConflict() => context.Response.StatusCode.ShouldBe(StatusCodes.Status409Conflict);

        void ItShouldSayWhy() => body.ShouldContain("Budget.Changed");
    }

    [Test]
    public async Task AFormOnTheBudgetPageLosesTheRace()
    {
        DefaultHttpContext context = NewContext(htmx: true);

        IResult? answer = await RunAsync(context, () => throw new DbUpdateConcurrencyException("The budget moved"));
        await answer!.ExecuteAsync(context);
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
        DefaultHttpContext context = NewContext(htmx: false);

        Exception? thrown = null;
        try
        {
            await RunAsync(context, () => throw new InvalidOperationException("Something else"));
        }
        catch (InvalidOperationException exception)
        {
            thrown = exception;
        }

        ItShouldNotHideIt();

        void ItShouldNotHideIt() => thrown.ShouldNotBeNull();
    }

    private static async Task<IResult?> RunAsync(DefaultHttpContext context, Func<object?> next)
    {
        BudgetConflictFilter filter = new();
        EndpointFilterInvocationContext invocation = new DefaultEndpointFilterInvocationContext(context);
        object? result = await filter.InvokeAsync(invocation, _ => ValueTask.FromResult(next()));
        return result as IResult;
    }

    private static DefaultHttpContext NewContext(bool htmx)
    {
        DefaultHttpContext context = new();
        context.Response.Body = new MemoryStream();
        context.RequestServices = new ServiceCollection().AddSingleton<Microsoft.Extensions.Logging.ILoggerFactory>(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance).BuildServiceProvider();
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
}
