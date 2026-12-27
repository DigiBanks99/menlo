using Menlo.Api.Features;
using Menlo.Api.Receipts;
using Menlo.Api.Statements;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using System.Text;

namespace Menlo.Api.Ui.Receipts;

/// <summary>
/// The server-sent events stream that keeps open pages up to date: <c>GET /api/receipts/events</c>. It sends HTML
/// fragments, so the same components that render a page render what is pushed, as three events: <c>receipts</c>, the
/// receipts list, <c>receipt-count</c>, how many receipts are waiting to be checked, and <c>count</c>, how many receipts
/// and statements are. It sends them when it opens (a reconnect after a
/// dropped connection catches up that way) and again each time either changes. Between changes it sends a comment
/// every <see cref="HeartbeatKey"/> (30 seconds by default), so Cloudflare doesn't drop an idle connection.
/// </summary>
internal static class ReceiptEventsEndpoint
{
    /// <summary>The configuration key of the heartbeat interval.</summary>
    public const string HeartbeatKey = "Menlo:Receipts:Events:Heartbeat";

    private static readonly TimeSpan DefaultHeartbeat = TimeSpan.FromSeconds(30);

    public static RouteGroupBuilder MapReceiptEvents(this RouteGroupBuilder api)
    {
        api
            .MapGet("/receipts/events", Stream)
            .WithTags("Receipts")
            .WithName("ReceiptEvents")
            .WithSummary("Streams receipt changes as server-sent events: the receipts list and the waiting count, as HTML.")
            .Produces(StatusCodes.Status200OK, contentType: "text/event-stream")
            .RequireBudgetFeature();

        return api;
    }

    private static async Task Stream(HttpContext context, [FromServices] ReceiptEvents events, [FromServices] ReceiptHandlers handlers, [FromServices] StatementHandlers statements, [FromServices] IConfiguration configuration)
    {
        TimeSpan heartbeat = configuration.GetValue(HeartbeatKey, DefaultHeartbeat);
        CancellationToken cancellationToken = context.RequestAborted;
        HttpResponse response = context.Response;

        response.ContentType = "text/event-stream";
        // Nothing may hold the stream back or squash it: not a cache, not a proxy's buffer, not compression
        response.Headers.CacheControl = "no-store, no-transform";
        response.Headers["X-Accel-Buffering"] = "no";
        context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

        // Listening starts before the first state is read, so a change in between isn't missed
        using ReceiptSubscription subscription = events.Subscribe();

        try
        {
            await SendStateAsync(context, handlers, statements, cancellationToken);

            while (!cancellationToken.IsCancellationRequested)
            {
                if (await subscription.WaitAsync(heartbeat, cancellationToken))
                {
                    await SendStateAsync(context, handlers, statements, cancellationToken);
                }
                else
                {
                    await WriteAsync(response, ": heartbeat\n\n", cancellationToken);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The page went away
        }
    }

    private static async Task SendStateAsync(HttpContext context, ReceiptHandlers handlers, StatementHandlers statements, CancellationToken cancellationToken)
    {
        IReadOnlyList<ReceiptSummaryDto> receipts = await handlers.ListAllAsync(cancellationToken);

        string list = await RenderAsync<ReceiptList>(context, new ReceiptListModel(
            [.. receipts.Select(ReceiptRowModel.From)]));
        string receiptCount = await RenderAsync<ReceiptCount>(context, new ReceiptCountModel(receipts.Count));
        string count = await RenderAsync<ReceiptCount>(context, new ReceiptCountModel(receipts.Count, await statements.CountWaitingAsync(cancellationToken)));

        await WriteAsync(context.Response, Event("receipts", list) + Event("receipt-count", receiptCount) + Event("count", count), cancellationToken);
    }

    // Each line of the data is a field of its own, as the format asks
    private static string Event(string name, string html)
    {
        StringBuilder text = new StringBuilder("event: ").Append(name).Append('\n');
        foreach (string line in html.Split('\n'))
        {
            text.Append("data: ").Append(line.TrimEnd('\r')).Append('\n');
        }

        return text.Append('\n').ToString();
    }

    private static async Task WriteAsync(HttpResponse response, string text, CancellationToken cancellationToken)
    {
        await response.WriteAsync(text, cancellationToken);
        await response.Body.FlushAsync(cancellationToken);
    }

    private static async Task<string> RenderAsync<TComponent>(HttpContext context, object model)
        where TComponent : IComponent
    {
        await using HtmlRenderer renderer = new(context.RequestServices, context.RequestServices.GetRequiredService<ILoggerFactory>());

        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            ParameterView parameters = ParameterView.FromDictionary(new Dictionary<string, object?> { ["Model"] = model });
            return (await renderer.RenderComponentAsync<TComponent>(parameters)).ToHtmlString();
        });
    }
}
