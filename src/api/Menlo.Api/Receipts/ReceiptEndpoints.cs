using CSharpFunctionalExtensions;
using Menlo.Api.Auth.Policies;
using Menlo.Api.Budget;
using Menlo.Api.Features;
using Menlo.Api.Receipts.Photos;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Purchases.Errors;
using Menlo.Lib.Receipts.Errors;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Receipts;

/// <summary>
/// The JSON endpoints for a budget year's receipts. Like the rest of the budget they answer 404 while
/// <c>Features:Budget</c> is off, and every signed-in member may use them.
/// </summary>
public static class ReceiptEndpoints
{
    public static IHostApplicationBuilder AddMenloReceipts(this IHostApplicationBuilder builder)
    {
        ReceiptPhotoConverter.LimitResources();
        builder.Services.AddSingleton<ReceiptEvents>();
        builder.Services.AddScoped<ReceiptHandlers>();
        builder.Services.AddScoped<Menlo.Api.Ui.Receipts.ReceiptCheckLoader>();
        builder.Services.AddScoped<ReceiptSplitProposer>();
        builder.Services.AddOptions<ReceiptReadingOptions>().Bind(builder.Configuration.GetSection(ReceiptReadingOptions.SectionName));
        builder.Services.AddHostedService<ReceiptReadingWorker>();
        return builder;
    }

    public static RouteGroupBuilder MapReceiptEndpoints(this RouteGroupBuilder api)
    {
        RouteGroupBuilder receipts = api
            .MapGroup("/budgets/{year:int}/receipts")
            .WithTags("Receipts")
            .RequireBudgetFeature();

        receipts
            .MapPost("/", Send)
            .WithName("SendReceipt")
            .WithSummary("Sends 1 to 3 photos of a slip, as multipart/form-data, to be read in the background.")
            .Produces<ReceiptDto>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .WithMetadata(new RequestSizeLimitAttribute(ReceiptUpload.MaxRequestBytes));

        receipts
            .MapGet("/", List)
            .WithName("ListReceipts")
            .WithSummary("Lists the year's receipts not yet saved or discarded, with their status, newest first.");

        receipts
            .MapGet("/{id:guid}", Get)
            .WithName("GetReceipt")
            .WithSummary("Gets one receipt, with what was read from it.");

        receipts
            .MapGet("/{id:guid}/photos/{n:int}", GetPhoto)
            .WithName("GetReceiptPhoto")
            .WithSummary("Gets photo n of a receipt, from 1, as a JPEG.")
            .Produces(StatusCodes.Status200OK, contentType: "image/jpeg");

        receipts
            .MapGet("/{id:guid}/check", Check)
            .WithName("CheckReceipt")
            .WithSummary("Checks a receipt that has been read: the payment filled in, the fields that couldn't be read and what the rules flag. 409 while it is waiting or being read.")
            .Produces<ReceiptCheckDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        receipts
            .MapPost("/{id:guid}/payment", SaveAsPayment)
            .WithName("SaveReceiptAsPayment")
            .WithSummary("Saves a checked receipt as a payment, by the rules of recording one, keeps its items, as they were read or as they are sent, as a purchase, sorts the items that have an answer into products, and deletes the receipt and its photos. A refused payment leaves the receipt. A possible duplicate is a 409 with the payment it matches, unless saveAnyway is set. An answer needs a member who can edit the budget.")
            .Produces<PaymentDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        receipts
            .MapDelete("/{id:guid}", Discard)
            .WithName("DiscardReceipt")
            .WithSummary("Discards a receipt, photos and all.");

        return api;
    }

    private static async Task<IResult> Send(
        int year,
        HttpRequest request,
        [FromServices] ReceiptHandlers handlers,
        CancellationToken cancellationToken)
    {
        if (await ReceiptUpload.ReadAsync(request, cancellationToken) is not { } upload)
        {
            return Results.Problem(
                title: "Not a photo upload",
                detail: "Send the photos as multipart/form-data.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        Result<ReceiptDto, ReceiptError> sent = await handlers.SendAsync(year, upload, cancellationToken);
        return sent.IsSuccess
            ? Results.Accepted($"/api/budgets/{year}/receipts/{sent.Value.Id}", sent.Value)
            : Results.Problem(
                title: "The receipt can't be sent",
                detail: sent.Error.Message,
                statusCode: StatusCodes.Status400BadRequest,
                extensions: new Dictionary<string, object?> { ["code"] = sent.Error.Code });
    }

    private static async Task<IResult> List(int year, [FromServices] ReceiptHandlers handlers, CancellationToken cancellationToken) =>
        Results.Ok(await handlers.ListAsync(year, cancellationToken));

    private static async Task<IResult> Get(int year, Guid id, [FromServices] ReceiptHandlers handlers, CancellationToken cancellationToken) =>
        await handlers.GetAsync(year, id, cancellationToken) is { } receipt
            ? Results.Ok(receipt)
            : Results.NotFound();

    private static async Task<IResult> Check(int year, Guid id, [FromServices] ReceiptHandlers handlers, CancellationToken cancellationToken)
    {
        Result<ReceiptCheckDto, ReceiptError> check = await handlers.CheckAsync(year, id, cancellationToken);

        return check.IsSuccess ? Results.Ok(check.Value) : Problem(check.Error);
    }

    private static async Task<IResult> SaveAsPayment(
        int year,
        Guid id,
        SaveReceiptRequest request,
        HttpContext context,
        [FromServices] ReceiptHandlers handlers,
        [FromServices] IAuthorizationService authorization,
        CancellationToken cancellationToken)
    {
        if (request.Checked.HasAnswers && !(await authorization.AuthorizeAsync(context.User, MenloPolicies.CanEditBudget)).Succeeded)
        {
            return Results.Forbid();
        }

        Result<PaymentDto, Error> saved = await handlers.SaveAsPaymentAsync(year, id, request.Payment, request.Checked, cancellationToken);

        return saved.IsSuccess
            ? Results.Created($"/api/budgets/{year}/payments/{saved.Value.Id}", saved.Value)
            : Problem(saved.Error);
    }

    // A receipt that isn't in the year is a 404, and one still being read is a 409; anything else is the payment's
    private static IResult Problem(Error error) =>
        error switch
        {
            ReceiptNotFoundError => Results.Problem(
                title: "Not found in the year's receipts",
                detail: error.Message,
                statusCode: StatusCodes.Status404NotFound,
                extensions: new Dictionary<string, object?> { ["code"] = error.Code }),
            InvalidReceiptStatusError => Results.Problem(
                title: "The receipt hasn't been read yet",
                detail: error.Message,
                statusCode: StatusCodes.Status409Conflict,
                extensions: new Dictionary<string, object?> { ["code"] = error.Code }),
            InvalidReceiptItemsError or PurchaseError => Results.Problem(
                title: "The items can't be kept",
                detail: error.Message,
                statusCode: StatusCodes.Status400BadRequest,
                extensions: new Dictionary<string, object?> { ["code"] = error.Code }),
            _ => PaymentEndpoints.Problem(error, "The payment can't be recorded", missingIsNotFound: false)
        };

    private static async Task<IResult> GetPhoto(
        int year,
        Guid id,
        int n,
        [FromServices] ReceiptHandlers handlers,
        CancellationToken cancellationToken) =>
        await handlers.GetPhotoAsync(year, id, n, cancellationToken) is { } jpeg
            ? Results.File(jpeg, "image/jpeg")
            : Results.NotFound();

    private static async Task<IResult> Discard(int year, Guid id, [FromServices] ReceiptHandlers handlers, CancellationToken cancellationToken) =>
        await handlers.DiscardAsync(year, id, cancellationToken)
            ? Results.NoContent()
            : Results.NotFound();
}
