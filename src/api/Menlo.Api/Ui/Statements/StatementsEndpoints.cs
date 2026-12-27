using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Features;
using Menlo.Api.Statements;
using Menlo.Api.Ui.Shared;
using Menlo.Application.Auth;
using Menlo.Lib.Statements.Entities;
using Menlo.Lib.Statements.Errors;
using Menlo.Lib.Statements.ValueObjects;
using Menlo.Ui.Components;
using Microsoft.AspNetCore.Mvc;
using System.Globalization;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Statements;

/// <summary>
/// The statements pages: upload a statement, see the rows read from it, say which days it covers when that couldn't be
/// read, and discard it. They answer 404 while <c>Features:Budget</c> is off, and every signed-in member may use them.
/// </summary>
internal static class StatementsEndpoints
{
    public static IEndpointRouteBuilder MapStatementPages(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder statements = app.MapGroup(StatementsUrls.Path).RequireBudgetFeature();

        statements.MapGet(string.Empty, Page);
        statements
            .MapPost(string.Empty, Upload)
            .WithMetadata(new RequestSizeLimitAttribute(StatementUpload.MaxRequestBytes));
        statements.MapGet("{id:guid}", Statement);
        statements.MapPost("{id:guid}/period", SetPeriod);
        statements.MapPost("{id:guid}/discard", Discard);

        return app;
    }

    private static async Task<IResult> Page(
        HttpContext context,
        [FromServices] StatementHandlers handlers,
        [FromServices] MemberHandlers memberHandlers,
        [FromServices] CurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<MemberDto> members = await memberHandlers.ListAsync(cancellationToken);
        IReadOnlyList<StatementSummary> statements = await handlers.ListAsync(cancellationToken);

        return Render.Page<StatementsPage>(context, new StatementsPageModel(
            StatementUploadFormModel.For(members, currentUser.Value?.UserId.Value),
            [.. statements.Select(statement => StatementListItemModel.From(statement, members))]));
    }

    // The PDF is read straight off the request body, so it is never buffered to a temporary file
    private static async Task<IResult> Upload(
        HttpContext context,
        [FromServices] StatementHandlers handlers,
        [FromServices] MemberHandlers memberHandlers,
        CancellationToken cancellationToken)
    {
        StatementUpload upload = await ReadUploadAsync(context.Request, cancellationToken);
        Result<StatementId, StatementError> uploaded = await handlers.UploadAsync(upload, cancellationToken);
        if (uploaded.IsSuccess)
        {
            return Navigate.To(context, StatementsUrls.Statement(uploaded.Value.Value));
        }

        IReadOnlyList<MemberDto> members = await memberHandlers.ListAsync(cancellationToken);
        return Render.Invalid<StatementUploadForm>(StatementUploadFormModel.For(members, upload.MemberId).Refused(uploaded.Error));
    }

    // A request over the size limit is cut off while it is read, and is refused like any file that is too large
    private static async Task<StatementUpload> ReadUploadAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return await StatementUpload.ReadAsync(request, cancellationToken);
        }
        catch (BadHttpRequestException exception) when (exception.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return new StatementUpload(null, IsTooLarge: true, null);
        }
    }

    private static async Task<IResult> Statement(
        Guid id,
        HttpContext context,
        [FromServices] StatementHandlers handlers,
        [FromServices] MemberHandlers memberHandlers,
        CancellationToken cancellationToken)
    {
        if (await handlers.GetAsync(id, cancellationToken) is not { } statement)
        {
            return Gone(context);
        }

        IReadOnlyList<MemberDto> members = await memberHandlers.ListAsync(cancellationToken);
        return Render.Page<StatementPage>(context, StatementPageModel.From(statement, members));
    }

    private static async Task<IResult> SetPeriod(
        Guid id,
        HttpContext context,
        [FromServices] StatementHandlers handlers,
        CancellationToken cancellationToken)
    {
        IFormCollection submitted = await context.Request.ReadFormAsync(cancellationToken);
        StatementPeriodFormModel form = new(
            StatementsUrls.Period(id),
            submitted[StatementPeriodFormModel.FirstDayField].ToString(),
            submitted[StatementPeriodFormModel.LastDayField].ToString(),
            FormErrors.None);

        DateOnly? firstDay = ParseDay(form.FirstDay);
        DateOnly? lastDay = ParseDay(form.LastDay);
        FormErrors errors = FormErrors.None;
        if (firstDay is null)
        {
            errors.Add(StatementPeriodFormModel.FirstDayField, "Enter the first day the statement covers.");
        }

        if (lastDay is null)
        {
            errors.Add(StatementPeriodFormModel.LastDayField, "Enter the last day the statement covers.");
        }

        if (firstDay is not { } first || lastDay is not { } last)
        {
            return Render.Invalid<StatementPeriodForm>(form with { Errors = errors });
        }

        Result<StatementPeriod, StatementError> period = StatementPeriod.Create(first, last);
        UnitResult<StatementError> set = period.IsSuccess
            ? await handlers.SetPeriodAsync(id, period.Value, cancellationToken)
            : UnitResult.Failure(period.Error);
        if (set.IsSuccess)
        {
            Flash.Set(context, "Days covered saved.");
            return Navigate.To(context, StatementsUrls.Statement(id));
        }

        return set.Error switch
        {
            StatementNotFoundError => Gone(context),

            // Someone else said which days first: show what they said
            StatementPeriodKnownError => Navigate.To(context, StatementsUrls.Statement(id)),
            _ => Render.Invalid<StatementPeriodForm>(form with { Errors = errors.Add(StatementPeriodFormModel.LastDayField, set.Error.Message) })
        };
    }

    private static async Task<IResult> Discard(
        Guid id,
        HttpContext context,
        [FromServices] StatementHandlers handlers,
        CancellationToken cancellationToken)
    {
        if (!await handlers.DiscardAsync(id, cancellationToken))
        {
            return Gone(context);
        }

        Flash.Set(context, "Statement discarded.");
        return Navigate.To(context, StatementsUrls.Path);
    }

    private static IResult Gone(HttpContext context)
    {
        Flash.Set(context, "That statement is already gone.", MnlTone.Info);
        return Navigate.To(context, StatementsUrls.Path);
    }

    private static DateOnly? ParseDay(string? text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly day) ? day : null;
}
