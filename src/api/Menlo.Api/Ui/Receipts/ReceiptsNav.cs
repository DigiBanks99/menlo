using Menlo.Api.Receipts;
using Menlo.Api.Statements;
using Menlo.Api.Ui.Shared;
using Menlo.Ui.Layouts;
using Microsoft.AspNetCore.Components;

namespace Menlo.Api.Ui.Receipts;

/// <summary>
/// The count of receipts and statements waiting to be checked, on every page that has the navigation. An endpoint filter counts them
/// before the page is built, because a page's context is built without waiting on anything.
/// </summary>
internal static class ReceiptsNav
{
    /// <summary>The address of the server-sent events stream that pushes receipt changes.</summary>
    public const string EventsPath = "/api/receipts/events";

    private const string CountItem = "Menlo.ReceiptsWaiting";

    /// <summary>The attributes that make a badge swap its content for each "count" event.</summary>
    public static IReadOnlyDictionary<string, object> BadgeAttributes { get; } =
        new Dictionary<string, object> { ["sse-swap"] = "count" };

    /// <summary>
    /// Counts the receipts and statements waiting for a page request, while the budget is on, and keeps the count for the page. The count is
    /// left out, not an error, when it can't be had: the navigation is still worth showing.
    /// </summary>
    public static async ValueTask<object?> CountAsync(EndpointFilterInvocationContext invocation, EndpointFilterDelegate next)
    {
        HttpContext context = invocation.HttpContext;

        if (HttpMethods.IsGet(context.Request.Method)
            && context.RequestServices.GetRequiredService<IConfiguration>().GetValue(PageContext.BudgetFeatureFlag, defaultValue: false))
        {
            try
            {
                ReceiptHandlers handlers = context.RequestServices.GetRequiredService<ReceiptHandlers>();
                StatementHandlers statements = context.RequestServices.GetRequiredService<StatementHandlers>();
                context.Items[CountItem] = new ReceiptCountModel(
                    await handlers.CountWaitingToBeCheckedAsync(context.RequestAborted),
                    await statements.CountWaitingAsync(context.RequestAborted));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                context.RequestServices.GetRequiredService<ILoggerFactory>()
                    .CreateLogger(typeof(ReceiptsNav).FullName!)
                    .CountingReceiptsFailed(ex);
            }
        }

        return await next(invocation);
    }

    /// <summary>The count the filter kept for this request, or zero.</summary>
    public static ReceiptCountModel CountOf(HttpContext context) =>
        context.Items.TryGetValue(CountItem, out object? count) && count is ReceiptCountModel waiting ? waiting : new ReceiptCountModel(0);

    /// <summary>The Budgets navigation item, with the count in a badge that stays up to date.</summary>
    public static MnlNavItem WithCount(MnlNavItem budgets, ReceiptCountModel count) =>
        budgets with { Badge = CountFragment(count), BadgeAttributes = BadgeAttributes };

    /// <summary>The count as the badge holds it.</summary>
    public static RenderFragment CountFragment(ReceiptCountModel count) => builder =>
    {
        builder.OpenComponent<ReceiptCount>(0);
        builder.AddComponentParameter(1, nameof(ReceiptCount.Model), count);
        builder.CloseComponent();
    };
}

internal static partial class ReceiptsNavLog
{
    [LoggerMessage(LogLevel.Warning, "Counting the receipts and statements waiting to be checked failed. The navigation shows no count.")]
    public static partial void CountingReceiptsFailed(this ILogger logger, Exception exception);
}
