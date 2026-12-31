using CSharpFunctionalExtensions;
using Menlo.Api.Auth.Policies;
using Menlo.Api.Features;
using Menlo.Api.Ui.Shared;
using Menlo.Application.Purchases;
using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.Errors;
using Menlo.Lib.Purchases.ValueObjects;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Purchases;

/// <summary>
/// The page where product groups are added, renamed and joined.
/// </summary>
internal static class ProductGroupEndpoints
{
    public static IEndpointRouteBuilder MapProductGroupPages(this IEndpointRouteBuilder app)
    {
        app.MapGet(ProductUrls.Groups, Page).RequireBudgetFeature().RequireAuthorization(MenloPolicies.CanViewBudget);

        RouteGroupBuilder edit = app.MapGroup(ProductUrls.Groups).RequireBudgetFeature().RequireAuthorization(MenloPolicies.CanEditBudget);
        edit.MapPost("/", Add);
        edit.MapGet("/{id:guid}/name", NameForm);
        edit.MapPost("/{id:guid}/name", Rename);
        edit.MapGet("/{id:guid}/join", JoinForm);
        edit.MapPost("/{id:guid}/join", Join);

        return app;
    }

    private static async Task<IResult> Page(
        HttpContext context,
        [FromServices] ProductBrowser browser,
        [FromServices] IAuthorizationService authorization,
        CancellationToken cancellationToken)
    {
        AuthorizationResult edit = await authorization.AuthorizeAsync(context.User, MenloPolicies.CanEditBudget);

        return Render.Page<ProductGroupsPage>(context, ProductGroupsModel.Of(await browser.GroupsAsync(cancellationToken), edit.Succeeded));
    }

    private static async Task<IResult> Add(
        HttpContext context,
        [FromServices] ProductBrowser browser,
        [FromServices] ProductGroups groups,
        CancellationToken cancellationToken)
    {
        IFormCollection sent = await context.Request.ReadFormAsync(cancellationToken);
        string name = sent[RenameStep.Field].ToString();
        Result<IReadOnlyList<AskedGroup>, PurchaseError> asked = await groups.AddAsync([name], cancellationToken);
        PurchaseError? error = asked.IsFailure ? asked.Error
            : asked.Value[0] is { Added: false } known ? new ProductGroupNameTakenError(known.Id, known.Name)
            : null;

        return error is null
            ? await SavedAsync(context, browser, $"{asked.Value[0].Name} was added.", cancellationToken)
            : Render.Invalid<AddGroupForm>(new AddGroupModel(name, error.Message));
    }

    private static async Task<IResult> NameForm(Guid id, HttpContext context, [FromServices] ProductBrowser browser, CancellationToken cancellationToken) =>
        await browser.FindAsync(new ProductGroupId(id), cancellationToken) is { } group
            ? Corrections.Ask(context, group.Name, new RenameStep(ProductUrls.Name(group.Id), group.Name))
            : Corrections.Changed(context);

    private static async Task<IResult> Rename(
        Guid id,
        HttpContext context,
        [FromServices] ProductBrowser browser,
        [FromServices] ProductGroups groups,
        CancellationToken cancellationToken)
    {
        ProductGroupId groupId = new(id);
        IFormCollection sent = await context.Request.ReadFormAsync(cancellationToken);
        string name = sent[RenameStep.Field].ToString();
        Result<string, PurchaseError> renamed = await groups.RenameAsync(groupId, name, cancellationToken);
        if (renamed.IsSuccess)
        {
            return await SavedAsync(context, browser, $"Renamed to {renamed.Value}.", cancellationToken);
        }

        if (renamed.Error is ItemChangedError || await browser.FindAsync(groupId, cancellationToken) is not { } group)
        {
            return Corrections.Changed(context);
        }

        JoinInstead? join = renamed.Error is ProductGroupNameTakenError taken ? new JoinInstead("Join the two", ProductUrls.Join(groupId, taken.Other)) : null;

        return Corrections.Refused(group.Name, new RenameStep(ProductUrls.Name(groupId), name, renamed.Error.Message, join));
    }

    private static async Task<IResult> JoinForm(
        Guid id,
        HttpContext context,
        [FromServices] ProductBrowser browser,
        [FromServices] ProductCatalogue catalogue,
        CancellationToken cancellationToken,
        [FromQuery(Name = NewProductFormModel.GroupField)] string? other = null)
    {
        ProductGroupId groupId = new(id);
        IReadOnlyList<ProductGroup> groups = await catalogue.GroupsAsync(cancellationToken);
        if (groups.FirstOrDefault(group => group.Id == groupId) is not { } group)
        {
            return Corrections.Changed(context);
        }

        ProductGroup[] others = [.. groups.Where(other => other.Id != groupId)];
        if (Guid.TryParse(other, out Guid otherId) && others.FirstOrDefault(group => group.Id == new ProductGroupId(otherId)) is { } stays)
        {
            return Corrections.Ask(context, group.Name, new ConfirmJoinStep(
                $"Join {group.Name} with {stays.Name}?",
                PurchasesPresentation.JoinedAfterwards(await browser.CountAsync(groupId, cancellationToken), group.Name, stays.Name),
                ProductUrls.Join(groupId),
                NewProductFormModel.GroupField,
                stays.Id.ToString(),
                ProductUrls.Join(groupId)));
        }

        return Corrections.Ask(context, group.Name, new PickGroupStep(
            "Join with",
            NewProductFormModel.OptionsOf(others),
            null,
            "Continue",
            CorrectionModel.GoTo(ProductUrls.Join(groupId)),
            other is null ? null : "Choose a group."));
    }

    private static async Task<IResult> Join(
        Guid id,
        HttpContext context,
        [FromServices] ProductBrowser browser,
        [FromServices] ProductGroups groups,
        CancellationToken cancellationToken)
    {
        IFormCollection sent = await context.Request.ReadFormAsync(cancellationToken);
        if (!Guid.TryParse(sent[NewProductFormModel.GroupField], out Guid other))
        {
            return Results.BadRequest();
        }

        Result<JoinedGroups, PurchaseError> joined = await groups.JoinAsync(new ProductGroupId(id), new ProductGroupId(other), cancellationToken);

        return joined.IsSuccess
            ? await SavedAsync(context, browser, $"{joined.Value.Gone} is now part of {joined.Value.Stays}, {PurchasesPresentation.Products(joined.Value.Products)}.", cancellationToken, focusTitle: true)
            : Corrections.Toast(context, joined.Error);
    }

    private static async Task<IResult> SavedAsync(HttpContext context, ProductBrowser browser, string message, CancellationToken cancellationToken, bool focusTitle = false)
    {
        new HxResponse().Toast(message).ClosePanel().SwapInto(ProductGroupsModel.Selector).Apply(context.Response);

        return Render.Fragment<ProductGroupsRegion>(ProductGroupsModel.Of(await browser.GroupsAsync(cancellationToken), canEdit: true) with { FocusTitle = focusTitle });
    }
}
