using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget;
using Menlo.Ui.Layouts;
using Microsoft.AspNetCore.Components;
using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The count of the agent's open suggestions for the current year, on the Budget navigation item of every page. An
/// endpoint filter counts them before the page is built, because a page's context is built without waiting on anything.
/// </summary>
internal static class BudgetAgentNav
{
    private const string CountItem = "Menlo.AgentSuggestions";

    /// <summary>
    /// Counts the open suggestions for a page request, while the budget is on, and keeps the count for the page. The
    /// count is left out, not an error, when it can't be had: the navigation is still worth showing.
    /// </summary>
    public static async ValueTask<object?> CountAsync(EndpointFilterInvocationContext invocation, EndpointFilterDelegate next)
    {
        HttpContext context = invocation.HttpContext;

        if (HttpMethods.IsGet(context.Request.Method)
            && context.RequestServices.GetRequiredService<IConfiguration>().GetValue(PageContext.BudgetFeatureFlag, defaultValue: false))
        {
            try
            {
                int year = BudgetCalendar.CurrentMonth(context.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow()).Year;
                context.Items[CountItem] = await context.RequestServices.GetRequiredService<BudgetAgentHandlers>()
                    .OpenSuggestionsAsync(year, context.RequestAborted);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                context.RequestServices.GetRequiredService<ILoggerFactory>()
                    .CreateLogger(typeof(BudgetAgentNav).FullName!)
                    .CountingSuggestionsFailed(ex);
            }
        }

        return await next(invocation);
    }

    /// <summary>The count the filter kept for this request, or zero.</summary>
    public static int CountOf(HttpContext context) =>
        context.Items.TryGetValue(CountItem, out object? count) && count is int open ? open : 0;

    /// <summary>The Budgets navigation item, with the count in a second pill.</summary>
    public static MnlNavItem WithSuggestions(MnlNavItem budgets, int open) =>
        budgets with { Marker = Fragment(open) };

    /// <summary>The count as the pill holds it: empty while there are none, which hides the pill.</summary>
    public static RenderFragment Fragment(int open) => builder =>
    {
        if (open > 0)
        {
            builder.OpenElement(0, "span");
            builder.AddAttribute(1, "data-testid", "agent-suggestion-count");
            builder.AddContent(2, open.ToString(CultureInfo.InvariantCulture));
            builder.CloseElement();
            builder.OpenElement(3, "span");
            builder.AddAttribute(4, "class", "mnl-visually-hidden");
            builder.AddContent(5, open == 1 ? " suggestion from the agent" : " suggestions from the agent");
            builder.CloseElement();
        }
    };
}

internal static partial class BudgetAgentNavLog
{
    [LoggerMessage(LogLevel.Warning, "Counting the agent's open suggestions failed. The navigation shows no count.")]
    public static partial void CountingSuggestionsFailed(this ILogger logger, Exception exception);
}
