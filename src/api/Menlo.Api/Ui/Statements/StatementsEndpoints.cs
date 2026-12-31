using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Features;
using Menlo.Api.Statements;
using Menlo.Api.Ui.Budgets;
using Menlo.Api.Ui.Receipts;
using Menlo.Api.Ui.Shared;
using Menlo.Application.Auth;
using Menlo.Application.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Statements.Errors;
using Menlo.Lib.Statements.ValueObjects;
using Menlo.Ui.Components;
using Microsoft.AspNetCore.Mvc;
using System.Globalization;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Statements;

/// <summary>
/// The statements pages: upload a statement, see the rows read from it, say which days it covers when that couldn't be
/// read, decide its rows and record them, and discard it. They answer 404 while <c>Features:Budget</c> is off, and every signed-in member may use them.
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
        statements.MapGet("not-found", NotFound);
        statements.MapGet("{id:guid}", Statement);
        statements.MapPost("{id:guid}/period", SetPeriod);
        statements.MapPost("{id:guid}/discard", Discard);
        statements.MapGet("{id:guid}/rows/{position:int}", Row);
        statements.MapPost("{id:guid}/rows/{position:int}", Choose);
        statements.MapGet("{id:guid}/rows/{position:int}/form", RowForm);
        statements.MapPost("{id:guid}/rows/{position:int}/form", RefreshRowForm);
        statements.MapPost("{id:guid}/rows/{position:int}/seen", MarkSeen);
        statements.MapGet("{id:guid}/suggestions", Suggestions);
        statements.MapPost("{id:guid}/confirm", Confirm);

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
            [.. statements.Select(statement => StatementListItemModel.From(statement, members))],
            ReceiptsQuery.From(context.Request).CloseUrl));
    }

    private static async Task<IResult> NotFound(
        HttpContext context,
        [FromServices] PlannedNotFoundHandler handler,
        [FromServices] BudgetPlanHandlers plans,
        [FromServices] MemberHandlers memberHandlers,
        [FromServices] TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        int year = BudgetQuery.From(context.Request, BudgetCalendar.CurrentMonth(timeProvider.GetUtcNow()).Year).Year;
        string closeUrl = ReceiptsQuery.From(context.Request).CloseUrl;

        return Render.Page<PlannedNotFoundPage>(
            context,
            await handler.GetAsync(year, cancellationToken) is { } report && await plans.GetAsync(year, cancellationToken) is { } plan
                ? PlannedNotFoundPageModel.For(report, plan, await memberHandlers.ListAsync(cancellationToken), closeUrl)
                : PlannedNotFoundPageModel.NoBudget(year, closeUrl));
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
        [FromServices] StatementReviewLoader loader,
        CancellationToken cancellationToken) =>
        await handlers.ReviewAsync(id, cancellationToken) is { } review
            ? Render.Page<StatementPage>(context, await loader.PageAsync(review, StatementQuery.From(id, context.Request), cancellationToken))
            : Gone(context);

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
        UnitResult<StatementError> discarded = await handlers.DiscardAsync(id, cancellationToken);
        if (discarded.IsFailure)
        {
            return Refused(context, discarded.Error);
        }

        Flash.Set(context, "Statement discarded.");
        return Navigate.To(context, StatementsUrls.Path);
    }

    // A row as it stands, which puts it back in the place of its form
    private static async Task<IResult> Row(
        Guid id,
        int position,
        HttpContext context,
        [FromServices] StatementHandlers handlers,
        [FromServices] StatementReviewLoader loader,
        CancellationToken cancellationToken) =>
        await handlers.ReviewAsync(id, cancellationToken) is { } review && await loader.RowAsync(review, position, cancellationToken) is { } row
            ? Render.Fragment<StatementRowItem>(row)
            : Gone(context);

    private static async Task<IResult> RowForm(
        Guid id,
        int position,
        HttpContext context,
        [FromServices] StatementHandlers handlers,
        [FromServices] StatementReviewLoader loader,
        CancellationToken cancellationToken)
    {
        if (await handlers.ReviewAsync(id, cancellationToken) is not { } review)
        {
            return Gone(context);
        }

        return await loader.FormAsync(review, position, null, cancellationToken) is { } form
            ? Render.Fragment<StatementRowForm>(form)
            : Refused(context, new StatementChangedError());
    }

    // The form again with what changed applied: what the row is, its kind, or a split added or removed
    private static async Task<IResult> RefreshRowForm(
        Guid id,
        int position,
        HttpContext context,
        [FromServices] StatementHandlers handlers,
        [FromServices] StatementReviewLoader loader,
        CancellationToken cancellationToken)
    {
        if (await handlers.ReviewAsync(id, cancellationToken) is not { } review)
        {
            return Gone(context);
        }

        IFormCollection submitted = await context.Request.ReadFormAsync(cancellationToken);

        return await loader.FormAsync(review, position, submitted, cancellationToken) is { } form
            ? Render.Fragment<StatementRowForm>(form.Apply(submitted["changed"].ToString()))
            : Refused(context, new StatementChangedError());
    }

    private static async Task<IResult> Choose(
        Guid id,
        int position,
        HttpContext context,
        [FromServices] StatementHandlers handlers,
        [FromServices] StatementReviewLoader loader,
        CancellationToken cancellationToken)
    {
        if (await handlers.ReviewAsync(id, cancellationToken) is not { } review)
        {
            return Gone(context);
        }

        IFormCollection submitted = await context.Request.ReadFormAsync(cancellationToken);
        if (await loader.FormAsync(review, position, submitted, cancellationToken) is not { } form)
        {
            return Refused(context, new StatementChangedError());
        }

        (StatementRowChoice? choice, FormErrors errors) = form.ToChoice(review.Row(position)!.Row.Amount!.Value);
        if (choice is not null)
        {
            Result<StatementReview, Error> chosen = await handlers.ChooseAsync(id, position, VersionOf(submitted), choice, cancellationToken);
            if (chosen.IsSuccess)
            {
                return await Saved(chosen.Value, position, context, loader, cancellationToken);
            }

            if (chosen.Error is StatementError and not StatementRowKindError)
            {
                return Refused(context, chosen.Error);
            }

            errors = errors.AddForm(chosen.Error.Message);
        }

        // The row's own line picker has no form to show the reason in, so the row does
        return submitted.ContainsKey(StatementRowFormModel.EditingField)
            ? Render.Invalid<StatementRowForm>(form with { Errors = errors })
            : Render.Invalid<StatementRowItem>((await loader.RowAsync(review, position, cancellationToken, errors.Form ?? "Choose what this row is."))!);
    }

    private static async Task<IResult> MarkSeen(
        Guid id,
        int position,
        HttpContext context,
        [FromServices] StatementHandlers handlers,
        [FromServices] StatementReviewLoader loader,
        CancellationToken cancellationToken)
    {
        IFormCollection submitted = await context.Request.ReadFormAsync(cancellationToken);
        Result<StatementReview, Error> seen = await handlers.MarkSeenAsync(id, position, VersionOf(submitted), cancellationToken);

        return seen.IsSuccess ? await Saved(seen.Value, position, context, loader, cancellationToken) : Refused(context, seen.Error);
    }

    // A page that shows an older version is left as it is: its next save says so, and loads the statement again
    private static async Task<IResult> Suggestions(
        Guid id,
        HttpContext context,
        [FromServices] StatementHandlers handlers,
        [FromServices] StatementReviewLoader loader,
        CancellationToken cancellationToken)
    {
        if (await handlers.ReviewAsync(id, cancellationToken) is not { } review)
        {
            return Gone(context);
        }

        IQueryCollection shown = context.Request.Query;
        if (!int.TryParse(shown["version"], NumberStyles.None, CultureInfo.InvariantCulture, out int version) || version != review.Statement.Version)
        {
            return Results.NoContent();
        }

        HashSet<int> waiting =
        [
            .. shown[StatementRegion.WaitingField]
                .Select(position => int.TryParse(position, NumberStyles.None, CultureInfo.InvariantCulture, out int row) ? row : 0)
        ];

        StatementSuggestedModel suggested = await loader.SuggestedAsync(review, waiting, cancellationToken);
        string confirms = suggested.Bar.ConfirmLabel is null ? string.Empty : suggested.Bar.Token;
        bool isAsShown = suggested.Suggesting?.Url is not null && suggested.Rows.Count == 0 && confirms == shown[StatementRegion.TokenField].ToString();

        return isAsShown ? Results.NoContent() : Render.Fragment<StatementSuggested>(suggested);
    }

    private static async Task<IResult> Confirm(
        Guid id,
        HttpContext context,
        [FromServices] StatementHandlers handlers,
        [FromServices] HomeLoanPlanner planner,
        [FromServices] StatementReviewLoader loader,
        CancellationToken cancellationToken)
    {
        IFormCollection submitted = await context.Request.ReadFormAsync(cancellationToken);
        Result<StatementConfirmed, StatementError> confirmed = await handlers.ConfirmAsync(id, submitted[StatementRegion.TokenField].ToString(), cancellationToken);
        if (confirmed.IsSuccess)
        {
            StatementConfirmed done = confirmed.Value;

            return new HxResponse()
                .Toast(planner.AndRepayment(StatementsPresentation.Decided(done.Recorded, done.Matched, done.LeftOut) ?? "Nothing was ready to confirm."))
                .Raise(UiEvents.StatementChanged)
                .NoContent(context);
        }

        // Nothing was saved, so the review is what it was, with why beside the rows
        return confirmed.Error is StatementRowsRefusedError refused && await handlers.ReviewAsync(id, cancellationToken) is { } review
            ? Render.Invalid<StatementReviewRegion>(await loader.PageAsync(review, new StatementQuery(id), cancellationToken, refused))
            : Refused(context, confirmed.Error);
    }

    // The row and the bar. The whole review loads again when it is finished, or when another row may have been for the same payment
    private static async Task<IResult> Saved(
        StatementReview review,
        int position,
        HttpContext context,
        StatementReviewLoader loader,
        CancellationToken cancellationToken)
    {
        StatementRowReview saved = review.Row(position)!;
        List<StatementRowReview> alike = [.. review.Rows.Where(row => !row.Row.IsDecided && row.Row.Amount == saved.Row.Amount && row.Row.Direction == saved.Row.Direction)];
        if (review.Statement.IsFinished || (alike.Count > 1 && alike.Exists(row => row.Matches.Count > 0)))
        {
            return new HxResponse().Raise(UiEvents.StatementChanged).NoContent(context);
        }

        return Render.Fragment<StatementRowSaved>(new StatementRowSavedModel(
            (await loader.RowAsync(review, position, cancellationToken))!,
            StatementReviewLoader.Bar(review) with { IsOutOfBand = true }));
    }

    private static int VersionOf(IFormCollection submitted) =>
        int.TryParse(submitted["version"], NumberStyles.None, CultureInfo.InvariantCulture, out int version) ? version : -1;

    // Nothing was saved: say why, and show the statement as it is now
    private static IResult Refused(HttpContext context, Error error) => error is StatementNotFoundError
        ? Gone(context)
        : new HxResponse().Toast(error.Message, MnlTone.Error).Raise(UiEvents.StatementChanged).NoContent(context);

    private static IResult Gone(HttpContext context)
    {
        Flash.Set(context, "That statement is already gone.", MnlTone.Info);
        return Navigate.To(context, StatementsUrls.Path);
    }

    private static DateOnly? ParseDay(string? text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly day) ? day : null;
}
