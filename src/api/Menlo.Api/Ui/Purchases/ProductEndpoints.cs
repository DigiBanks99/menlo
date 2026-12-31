using CSharpFunctionalExtensions;
using Menlo.Api.Auth.Policies;
using Menlo.Api.Features;
using Menlo.Api.Purchases;
using Menlo.Api.Ui.Errors;
using Menlo.Api.Ui.Shared;
using Menlo.Application.Purchases;
using Menlo.Lib.Purchases;
using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.Errors;
using Menlo.Lib.Purchases.ValueObjects;
using Menlo.Ui.Components;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Purchases;

/// <summary>
/// The page of a product, and the forms that correct it, its texts and its items.
/// </summary>
internal static class ProductEndpoints
{
    public static IEndpointRouteBuilder MapProductPages(this IEndpointRouteBuilder app)
    {
        app.MapGet($"{ProductUrls.Products}/{{id:guid}}", Page).RequireBudgetFeature().RequireAuthorization(MenloPolicies.CanViewBudget);

        RouteGroupBuilder edit = app.MapGroup(PurchasesQuery.Path).RequireBudgetFeature().RequireAuthorization(MenloPolicies.CanEditBudget);
        edit.MapGet("/products/{id:guid}/name", NameForm);
        edit.MapPost("/products/{id:guid}/name", Rename);
        edit.MapGet("/products/{id:guid}/group", GroupForm);
        edit.MapPost("/products/{id:guid}/group", ChangeGroup);
        edit.MapGet("/products/{id:guid}/join", JoinForm);
        edit.MapPost("/products/{id:guid}/join", Join);
        edit.MapGet("/spellings/{id:guid}/move", MoveSpellingForm);
        edit.MapPost("/spellings/{id:guid}/move", MoveSpelling);
        edit.MapGet("/items/{itemId}/move", MoveItemForm);
        edit.MapPost("/items/{itemId}/move", MoveItem);

        return app;
    }

    private static async Task<IResult> Page(
        Guid id,
        HttpContext context,
        [FromServices] ProductBrowser browser,
        [FromServices] IAuthorizationService authorization,
        CancellationToken cancellationToken)
    {
        ProductQuery query = ProductQuery.From(new ProductId(id), context.Request);
        AuthorizationResult edit = await authorization.AuthorizeAsync(context.User, MenloPolicies.CanEditBudget);

        // The link to another page of the items is gone when that was the last one, so the title over them takes focus
        return await browser.DetailsAsync(query.Id, query.Page, cancellationToken) is { } product
            ? Render.Page<ProductPage>(context, ProductPageModel.Of(product, query, edit.Succeeded) with { FocusItems = HxRequest.IsFragment(context.Request) })
            : Render.Page<NotFoundPage>(context, statusCode: StatusCodes.Status404NotFound);
    }

    private static async Task<IResult> NameForm(Guid id, HttpContext context, [FromServices] ProductBrowser browser, CancellationToken cancellationToken) =>
        await browser.FindAsync(new ProductId(id), cancellationToken) is { } product
            ? Ask(context, product, new RenameStep(ProductUrls.Name(product.Id), product.Name))
            : Corrections.Changed(context);

    private static async Task<IResult> Rename(
        Guid id,
        HttpContext context,
        [FromServices] ProductBrowser browser,
        [FromServices] ProductCorrections corrections,
        [FromServices] ItemMatchingSignal matching,
        CancellationToken cancellationToken)
    {
        ProductId productId = new(id);
        IFormCollection sent = await context.Request.ReadFormAsync(cancellationToken);
        string name = sent[RenameStep.Field].ToString();
        Result<string, PurchaseError> renamed = await corrections.RenameAsync(productId, name, cancellationToken);
        if (renamed.IsSuccess)
        {
            matching.Ask();
            return await SavedAsync(context, browser, $"Renamed to {renamed.Value}.", cancellationToken, tabTitle: $"{renamed.Value} · Menlo");
        }

        if (renamed.Error is ItemChangedError || await browser.FindAsync(productId, cancellationToken) is not { } product)
        {
            return Corrections.Changed(context);
        }

        JoinInstead? join = renamed.Error is ProductNameTakenError taken ? new JoinInstead("Join the two", ProductUrls.Join(productId, taken.Other)) : null;

        return Corrections.Refused(product.Name, new RenameStep(ProductUrls.Name(productId), name, renamed.Error.Message, join));
    }

    private static async Task<IResult> GroupForm(
        Guid id,
        HttpContext context,
        [FromServices] ProductBrowser browser,
        [FromServices] ProductCatalogue catalogue,
        CancellationToken cancellationToken) =>
        await browser.FindAsync(new ProductId(id), cancellationToken) is { } product
            ? Ask(context, product, GroupStep(product, await catalogue.GroupsAsync(cancellationToken)))
            : Corrections.Changed(context);

    private static async Task<IResult> ChangeGroup(
        Guid id,
        HttpContext context,
        [FromServices] ProductBrowser browser,
        [FromServices] ProductCatalogue catalogue,
        [FromServices] ProductCorrections corrections,
        CancellationToken cancellationToken)
    {
        ProductId productId = new(id);
        IFormCollection sent = await context.Request.ReadFormAsync(cancellationToken);
        string error = "Choose a group.";
        if (Guid.TryParse(sent[NewProductFormModel.GroupField], out Guid group))
        {
            Result<string, PurchaseError> changed = await corrections.ChangeGroupAsync(productId, new ProductGroupId(group), cancellationToken);
            if (changed.IsSuccess)
            {
                return await SavedAsync(context, browser, $"Moved to {changed.Value}.", cancellationToken);
            }

            error = changed.Error.Message;
        }

        return await browser.FindAsync(productId, cancellationToken) is { } product
            ? Corrections.Refused(product.Name, GroupStep(product, await catalogue.GroupsAsync(cancellationToken), error))
            : Corrections.Changed(context);
    }

    private static async Task<IResult> JoinForm(
        Guid id,
        HttpContext context,
        [FromServices] ProductBrowser browser,
        [FromServices] ProductCatalogue catalogue,
        CancellationToken cancellationToken,
        [FromQuery(Name = PurchasesEndpoints.ProductField)] Guid? other = null)
    {
        if (await browser.FindAsync(new ProductId(id), cancellationToken) is not { } product)
        {
            return Corrections.Changed(context);
        }

        // Without another product, or with one that is gone, there is one to choose
        if (other is { } otherId && otherId != id && await browser.FindAsync(new ProductId(otherId), cancellationToken) is { } stays)
        {
            JoinCounts counts = await browser.CountAsync(product.Id, cancellationToken);

            return Ask(context, product, new ConfirmJoinStep(
                $"Join {product.Name} with {stays.Name}?",
                PurchasesPresentation.JoinedAfterwards(counts, product.Name, stays.Name),
                ProductUrls.Join(product.Id),
                PurchasesEndpoints.ProductField,
                stays.Id.ToString(),
                ProductUrls.Join(product.Id)));
        }

        return Ask(context, product, new PickProductStep(
            "Which product is the same?",
            $"Everything of {product.Name} goes to the product you choose, which keeps its name and group.",
            await catalogue.SearchAsync(string.Empty, cancellationToken, product.Id),
            ProductUrls.Others(product.Id),
            CorrectionModel.GoTo(ProductUrls.Join(product.Id))));
    }

    private static async Task<IResult> Join(
        Guid id,
        HttpContext context,
        [FromServices] ProductCorrections corrections,
        [FromServices] ItemMatchingSignal matching,
        CancellationToken cancellationToken)
    {
        IFormCollection sent = await context.Request.ReadFormAsync(cancellationToken);
        if (!Guid.TryParse(sent[PurchasesEndpoints.ProductField], out Guid other))
        {
            return Results.BadRequest();
        }

        ProductId otherId = new(other);
        Result<JoinedProducts, PurchaseError> joined = await corrections.JoinAsync(new ProductId(id), otherId, cancellationToken);
        if (joined.IsFailure)
        {
            return Corrections.Toast(context, joined.Error);
        }

        matching.Ask();
        Flash.Set(context, $"{joined.Value.Gone} is now part of {joined.Value.Stays}.");

        return Navigate.To(context, new ProductQuery(otherId, View: ProductQuery.Current(context.Request)?.View).Url());
    }

    private static async Task<IResult> MoveSpellingForm(
        Guid id,
        HttpContext context,
        [FromServices] ProductBrowser browser,
        [FromServices] ProductCatalogue catalogue,
        CancellationToken cancellationToken)
    {
        SpellingId spellingId = new(id);
        if (await browser.SpellingAsync(spellingId, cancellationToken) is not { } spelling)
        {
            return Corrections.Changed(context);
        }

        return Corrections.Ask(context, spelling.Text, new PickProductStep(
            "Which product is it?",
            $"{PurchasesPresentation.Items(spelling.Items)} with this text go{(spelling.Items == 1 ? "es" : string.Empty)} along, and so do those you buy later. Items you moved by hand stay where they are.",
            await catalogue.SearchAsync(string.Empty, cancellationToken, spelling.Product),
            ProductUrls.Others(spelling.Product),
            CorrectionModel.Send(ProductUrls.Move(spellingId))));
    }

    private static async Task<IResult> MoveSpelling(
        Guid id,
        HttpContext context,
        [FromServices] ProductBrowser browser,
        [FromServices] ProductCorrections corrections,
        [FromServices] ItemMatchingSignal matching,
        CancellationToken cancellationToken)
    {
        IFormCollection sent = await context.Request.ReadFormAsync(cancellationToken);
        if (!Guid.TryParse(sent[PurchasesEndpoints.ProductField], out Guid product))
        {
            return Results.BadRequest();
        }

        Result<MovedSpelling, PurchaseError> moved = await corrections.MoveSpellingAsync(new SpellingId(id), new ProductId(product), cancellationToken);

        if (moved.IsFailure)
        {
            return Corrections.Toast(context, moved.Error);
        }

        matching.Ask();

        return await SavedAsync(context, browser, $"{moved.Value.Text} is now {moved.Value.To}, {PurchasesPresentation.Items(moved.Value.Items)}.", cancellationToken, focusItems: true);
    }

    private static async Task<IResult> MoveItemForm(
        PurchasedItemId itemId,
        HttpContext context,
        [FromServices] ProductBrowser browser,
        [FromServices] ProductCatalogue catalogue,
        CancellationToken cancellationToken)
    {
        if (await browser.ItemAsync(itemId, cancellationToken) is not { } item)
        {
            return Corrections.Changed(context);
        }

        // Another match follows a spelling, which can be moved itself, or was made by hand
        bool offersEvery = item.Text is not null && PurchasesPresentation.IsByMenlo(item.Origin);

        return Corrections.Ask(context, item.Text ?? "Text not read", new PickProductStep(
            "What is this item?",
            offersEvery ? "Only this item moves, unless you use it for every one." : "Only this item moves. Other items with the same text stay where they are.",
            await catalogue.SearchAsync(string.Empty, cancellationToken, item.Product),
            ProductUrls.Others(item.Product),
            CorrectionModel.Send(ProductUrls.Move(itemId)),
            OffersNotAProduct: true,
            ForEvery: offersEvery ? PurchasesPresentation.ForEvery(item.Text!, item.Shop) : null));
    }

    private static async Task<IResult> MoveItem(
        PurchasedItemId itemId,
        HttpContext context,
        [FromServices] ProductBrowser browser,
        [FromServices] ProductCorrections corrections,
        [FromServices] ItemSorting sorting,
        [FromServices] ItemMatchingSignal matching,
        CancellationToken cancellationToken)
    {
        IFormCollection sent = await context.Request.ReadFormAsync(cancellationToken);
        ProductId? productId = null;
        if (sent[PurchasesEndpoints.AnswerField] != PurchasesEndpoints.NotAProduct)
        {
            if (!Guid.TryParse(sent[PurchasesEndpoints.ProductField], out Guid product))
            {
                return Results.BadRequest();
            }

            productId = new ProductId(product);
        }

        if (sent.ContainsKey(PickProductStep.ForEveryField))
        {
            GivenAnswer given = productId is { } chosen ? chosen : new NotAProduct();
            Result<SavedAnswer, PurchaseError> saved = await sorting.AnswerAsync(itemId, given, cancellationToken);
            if (saved.IsFailure)
            {
                return Corrections.Toast(context, saved.Error);
            }

            matching.Ask();

            return await SavedAsync(context, browser, $"{PurchasesPresentation.Saved(saved.Value)}.", cancellationToken, focusItems: true);
        }

        Result<MovedItem, PurchaseError> moved = await corrections.MoveItemAsync(itemId, productId, cancellationToken);

        return moved.IsSuccess
            ? await SavedAsync(context, browser, $"The item was moved to {moved.Value.To.Name}.", cancellationToken, focusItems: true)
            : Corrections.Toast(context, moved.Error);
    }

    private static IResult Ask(HttpContext context, Product product, CorrectionStep step) => Corrections.Ask(context, product.Name, step);

    private static PickGroupStep GroupStep(Product product, IReadOnlyList<ProductGroup> groups, string? error = null) => new(
        "Group",
        NewProductFormModel.OptionsOf(groups),
        product.GroupId?.ToString(),
        "Save",
        CorrectionModel.Send(ProductUrls.Group(product.Id)),
        error);

    // The product's page as it was, or the receipt, with what changed
    private static async Task<IResult> SavedAsync(
        HttpContext context,
        ProductBrowser browser,
        string message,
        CancellationToken cancellationToken,
        bool focusItems = false,
        string? tabTitle = null)
    {
        if (PurchasesUrls.CurrentReceipt(context.Request) is { } receipt)
        {
            Flash.Set(context, message);
            return Navigate.To(context, receipt);
        }

        HxResponse response = new HxResponse().Toast(message).ClosePanel();
        if (ProductQuery.Current(context.Request) is not { } query
            || await browser.DetailsAsync(query.Id, query.Page, cancellationToken) is not { } product)
        {
            return response.NoContent(context);
        }

        response.SwapInto(ProductPageModel.Selector).Apply(context.Response);

        return Render.Fragment<ProductRegion>(ProductPageModel.Of(product, query, canEdit: true) with { FocusItems = focusItems, TabTitle = tabTitle });
    }
}

/// <summary>
/// The answers that every correction of a product or a group shares.
/// </summary>
internal static class Corrections
{
    /// <summary>Shows a step: on its own when the panel is open already, otherwise with the panel around it.</summary>
    public static IResult Ask(HttpContext context, string title, CorrectionStep step)
    {
        CorrectionModel model = new(title, step);

        return CorrectionModel.IsStep(context.Request) ? Render.Fragment<CorrectionStepView>(model) : Render.Fragment<CorrectionPanel>(model);
    }

    /// <summary>Shows a step again with what is wrong.</summary>
    public static IResult Refused(string title, CorrectionStep step) => Render.Invalid<CorrectionStepView>(new CorrectionModel(title, step));

    /// <summary>Says that something isn't there any more, and closes the panel.</summary>
    public static IResult Changed(HttpContext context) =>
        new HxResponse().Toast($"{new ItemChangedError().Message} Reload to see what it is now.", MnlTone.Warning).ClosePanel().NoContent(context);

    /// <summary>Says why nothing was saved. The panel stays open when another choice can still be made.</summary>
    public static IResult Toast(HttpContext context, PurchaseError error) => error is ItemChangedError
        ? Changed(context)
        : new HxResponse().Toast(error.Message, MnlTone.Warning).NoContent(context);
}
