using CSharpFunctionalExtensions;
using Menlo.Api.Auth.Policies;
using Menlo.Api.Features;
using Menlo.Api.Purchases;
using Menlo.Api.Ui.Errors;
using Menlo.Api.Ui.Shared;
using Menlo.Application.Purchases;
using Menlo.Lib.Purchases;
using Menlo.Lib.Purchases.Errors;
using Menlo.Lib.Purchases.ValueObjects;
using Menlo.Ui.Components;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Purchases;

/// <summary>
/// The Purchases page, where items are sorted into products, and the page of a receipt as it was saved. They answer 404
/// while <c>Features:Budget</c> is off.
/// </summary>
internal static class PurchasesEndpoints
{
    /// <summary>The field with a product that was chosen.</summary>
    public const string ProductField = "product";

    /// <summary>The query-string value with a product that can't be chosen.</summary>
    public const string ExceptKey = "except";

    /// <summary>What Not a product sends.</summary>
    public const string NotAProductValues = $$"""{"{{AnswerField}}":"{{NotAProduct}}"}""";

    /// <summary>The field that Not a product sends.</summary>
    public const string AnswerField = "answer";

    /// <summary>What Not a product says in it.</summary>
    public const string NotAProduct = "not-a-product";

    public static IEndpointRouteBuilder MapPurchasePages(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder read = app.MapGroup(PurchasesQuery.Path).RequireBudgetFeature().RequireAuthorization(MenloPolicies.CanViewBudget);
        read.MapGet("/", Page);
        read.MapGet("/products/search", Search);
        read.MapGet("/receipts/{purchaseId:guid}", Receipt);

        RouteGroupBuilder items = app.MapGroup($"{PurchasesQuery.Path}/items/{{itemId}}").RequireBudgetFeature().RequireAuthorization(MenloPolicies.CanEditBudget);
        items.MapPost("/answer", Answer);
        items.MapPost("/answer/undo", Undo);
        items.MapPost("/not-now", NotNow);

        app.MapProductPages();
        app.MapProductGroupPages();

        return app;
    }

    private static async Task<IResult> Page(
        HttpContext context,
        [FromServices] ItemSorting sorting,
        [FromServices] ProductCatalogue products,
        [FromServices] IProductSearch search,
        [FromServices] ProductBrowser browser,
        [FromServices] IAuthorizationService authorization,
        CancellationToken cancellationToken)
    {
        PurchasesQuery query = PurchasesQuery.From(context.Request);
        AuthorizationResult edit = await authorization.AuthorizeAsync(context.User, MenloPolicies.CanEditBudget);
        if (HxRequest.IsFragment(context.Request) && !PurchasesRegion.IsReload(context.Request))
        {
            // One part of the page was asked for, and the address has both. A reload was sent before the address had the next item.
            context.Response.Headers["HX-Replace-Url"] = query.Url();
        }

        PurchasesBrowseModel browse = await BrowseAsync(browser, query, edit.Succeeded, cancellationToken);
        if (PurchasesRegion.IsFound(context.Request))
        {
            return Render.Fragment<PurchasesBrowse>(browse with { Found = browse.Found with { FocusTitle = PurchasesRegion.IsBrowsing(context.Request) } });
        }

        IReadOnlyList<UnsortedItem> items = await sorting.ListAsync(cancellationToken);
        StepModel step = query.Step switch
        {
            _ when !edit.Succeeded => StepModel.Choices.WithoutProducts,
            SortingStep.Search => new StepModel.Search(await products.SearchAsync(string.Empty, cancellationToken)),
            SortingStep.New => new StepModel.New(NewProductFormModel.Empty(await products.GroupsAsync(cancellationToken))),
            _ => await ChoicesAsync(search, items, query, cancellationToken)
        };

        PurchasesPageModel model = PurchasesPageModel.Of(items, query, edit.Succeeded, step);

        return Render.Page<PurchasesPage>(context, new PurchasesScreenModel(model with { FocusTitle = PurchasesRegion.IsBack(context.Request) }, browse));
    }

    // A group that isn't there any more shows the groups
    private static async Task<PurchasesBrowseModel> BrowseAsync(ProductBrowser browser, PurchasesQuery query, bool canEdit, CancellationToken cancellationToken)
    {
        PurchasesFoundModel? found = null;
        if (query.Search is { } search)
        {
            found = PurchasesFoundModel.OfSearch(search, await browser.SearchAsync(search, cancellationToken));
        }
        else if (query.Group is { } filter)
        {
            string? name = filter.Id is { } id ? (await browser.FindAsync(id, cancellationToken))?.Name : PurchasesPresentation.NoGroup;
            found = name is null ? null : PurchasesFoundModel.OfGroup(name, filter, await browser.InGroupAsync(filter, cancellationToken));
        }

        return new PurchasesBrowseModel(
            PurchasesPresentation.Month(await browser.MonthAsync(cancellationToken)),
            query.Search ?? string.Empty,
            found ?? PurchasesFoundModel.OfGroups(await browser.GroupsAsync(cancellationToken), canEdit));
    }

    private static async Task<RazorComponentResult<ProductResults>> Search(
        [FromServices] ProductCatalogue products,
        CancellationToken cancellationToken,
        string q = "",
        Guid? except = null) =>
        Render.Fragment<ProductResults>(await products.SearchAsync(q.Trim(), cancellationToken, except is { } id ? new ProductId(id) : null));

    private static async Task<IResult> Answer(
        PurchasedItemId itemId,
        HttpContext context,
        [FromServices] ItemSorting sorting,
        [FromServices] ProductCatalogue products,
        [FromServices] IProductSearch search,
        [FromServices] ItemMatchingSignal matching,
        CancellationToken cancellationToken)
    {
        IFormCollection sent = await context.Request.ReadFormAsync(cancellationToken);
        if (GivenIn(sent) is not { } given)
        {
            return Results.BadRequest();
        }

        IReadOnlyList<UnsortedItem> before = await sorting.ListAsync(cancellationToken);
        FormErrors errors = new();
        if (given is NewProduct { GroupId: not null, NewGroup: not null })
        {
            errors.Add(NewProductFormModel.NewGroupField, "Pick a group or type a new one, not both.");
        }

        Result<SavedAnswer, PurchaseError> saved = default;
        if (errors.IsValid)
        {
            saved = await sorting.AnswerAsync(itemId, given, cancellationToken);
            if (saved.IsSuccess)
            {
                // A receipt that was saved at the same moment may have the same text
                matching.Ask();
                new HxResponse().Raise(UiEvents.PurchasesChanged).Apply(context.Response);
                UndoAnswerModel undo = new(PurchasesPresentation.Saved(saved.Value), itemId, saved.Value.SpellingId);

                return await NextAsync(context, sorting, search, before, itemId, undo, cancellationToken);
            }

            if (given is not NewProduct || saved.Error is AlreadySortedError or ItemChangedError)
            {
                return await RefusedAsync(context, sorting, search, before, itemId, saved.Error, cancellationToken);
            }

            Refuse(errors, saved.Error);
        }

        NewProductFormModel form = NewProductFormModel.Of(await products.GroupsAsync(cancellationToken), sent, errors);

        return Render.Invalid<ItemsToSort>(PurchasesPageModel.Of(before, new PurchasesQuery(itemId), canEdit: true, new StepModel.New(form)));
    }

    private static async Task<IResult> Undo(
        PurchasedItemId itemId,
        HttpContext context,
        [FromServices] ItemSorting sorting,
        [FromServices] IProductSearch search,
        CancellationToken cancellationToken)
    {
        IFormCollection sent = await context.Request.ReadFormAsync(cancellationToken);
        if (!Guid.TryParse(sent[UndoAnswerModel.SpellingField], out Guid spelling))
        {
            return Results.BadRequest();
        }

        UnitResult<PurchaseError> undone = await sorting.UndoAsync(itemId, new SpellingId(spelling), cancellationToken);
        if (undone.IsFailure)
        {
            new HxResponse().Toast(undone.Error.Message, MnlTone.Warning).Apply(context.Response);
        }
        else
        {
            new HxResponse().Raise(UiEvents.PurchasesChanged).Apply(context.Response);
        }

        return await RegionAsync(context, search, await sorting.ListAsync(cancellationToken), itemId, undo: null, cancellationToken);
    }

    private static async Task<IResult> NotNow(
        PurchasedItemId itemId,
        HttpContext context,
        [FromServices] ItemSorting sorting,
        [FromServices] IProductSearch search,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<UnsortedItem> before = await sorting.ListAsync(cancellationToken);
        UnitResult<PurchaseError> putOff = await sorting.PutOffAsync(itemId, cancellationToken);

        return putOff.IsSuccess
            ? await NextAsync(context, sorting, search, before, itemId, undo: null, cancellationToken)
            : await RefusedAsync(context, sorting, search, before, itemId, putOff.Error, cancellationToken);
    }

    private static async Task<IResult> Receipt(
        Guid purchaseId,
        HttpContext context,
        [FromServices] PurchaseHandlers handlers,
        [FromServices] IPurchases purchases,
        [FromServices] IAuthorizationService authorization,
        CancellationToken cancellationToken,
        [FromQuery(Name = PurchasesUrls.ItemKey)] string? marked = null)
    {
        if (await handlers.GetAsync(purchaseId, cancellationToken) is not { } purchase)
        {
            return Render.Page<NotFoundPage>(context, statusCode: StatusCodes.Status404NotFound);
        }

        int? position = PurchasesUrls.PositionIn(purchase, marked);
        AuthorizationResult edit = await authorization.AuthorizeAsync(context.User, MenloPolicies.CanEditBudget);

        return Render.Page<PurchaseReceiptPage>(context, PurchaseReceiptModel.Of(
            purchase,
            await purchases.AnswersOfAsync(new PurchaseId(purchaseId), cancellationToken),
            position,
            PurchasesUrls.CloseUrl(context.Request, purchase, position),
            edit.Succeeded));
    }

    private static GivenAnswer? GivenIn(IFormCollection sent)
    {
        if (sent[AnswerField] == NotAProduct)
        {
            return new NotAProduct();
        }

        if (sent.ContainsKey(ProductField))
        {
            return Guid.TryParse(sent[ProductField], out Guid product) ? new ProductId(product) : default(GivenAnswer?);
        }

        if (!sent.ContainsKey(NewProductFormModel.NameField))
        {
            return null;
        }

        string newGroup = sent[NewProductFormModel.NewGroupField].ToString();
        return new NewProduct(
            sent[NewProductFormModel.NameField],
            Guid.TryParse(sent[NewProductFormModel.GroupField], out Guid group) ? new ProductGroupId(group) : null,
            string.IsNullOrWhiteSpace(newGroup) ? null : newGroup);
    }

    private static void Refuse(FormErrors errors, PurchaseError error)
    {
        switch (error)
        {
            case InvalidProductNameError:
                errors.Add(NewProductFormModel.NameField, error.Message);
                break;
            case InvalidProductGroupNameError:
                errors.Add(NewProductFormModel.NewGroupField, error.Message);
                break;
            default:
                errors.AddForm(error.Message);
                break;
        }
    }

    private static async Task<IResult> RefusedAsync(
        HttpContext context,
        ItemSorting sorting,
        IProductSearch search,
        IReadOnlyList<UnsortedItem> before,
        PurchasedItemId item,
        PurchaseError error,
        CancellationToken cancellationToken)
    {
        new HxResponse().Toast(error.Message, MnlTone.Warning).Apply(context.Response);

        // Only the chosen product is gone, so the same item is still open
        return error is ProductGoneError
            ? await RegionAsync(context, search, before, item, undo: null, cancellationToken)
            : await NextAsync(context, sorting, search, before, item, undo: null, cancellationToken);
    }

    private static async Task<IResult> NextAsync(
        HttpContext context,
        ItemSorting sorting,
        IProductSearch search,
        IReadOnlyList<UnsortedItem> before,
        PurchasedItemId done,
        UndoAnswerModel? undo,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<UnsortedItem> after = await sorting.ListAsync(cancellationToken);

        return await RegionAsync(context, search, after, PurchasesPageModel.Next(before, after, done), undo, cancellationToken);
    }

    // The region with an item open, and its address, so that a reload shows the same
    private static async Task<RazorComponentResult<ItemsToSort>> RegionAsync(
        HttpContext context,
        IProductSearch search,
        IReadOnlyList<UnsortedItem> items,
        PurchasedItemId? open,
        UndoAnswerModel? undo,
        CancellationToken cancellationToken)
    {
        PurchasesQuery query = new(open);
        PurchasesPageModel model = PurchasesPageModel.Of(items, query, canEdit: true, await ChoicesAsync(search, items, query, cancellationToken));
        context.Response.Headers["HX-Replace-Url"] = (PurchasesQuery.Current(context.Request) with { Item = model.Open?.Id, Step = SortingStep.Choose }).Url();

        return Render.Fragment<ItemsToSort>(model with { FocusTitle = true, Undo = undo });
    }

    private static async Task<StepModel.Choices> ChoicesAsync(
        IProductSearch search,
        IReadOnlyList<UnsortedItem> items,
        PurchasesQuery query,
        CancellationToken cancellationToken) =>
        PurchasesPageModel.OpenIn(items, query) is { } open
            ? StepModel.Choices.Of(await search.FindAsync(open.Newest.Text, cancellationToken))
            : StepModel.Choices.WithoutProducts;
}
