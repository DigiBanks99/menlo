using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Purchases;
using Menlo.Api.Tests.Statements;
using Menlo.Application.Purchases;
using Menlo.Lib.Purchases;
using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.ValueObjects;
using Menlo.Lib.Receipts.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;

namespace Menlo.Api.Tests.Ui.Receipts;

/// <summary>
/// Saying what a receipt's items are on its check page, against PostgreSQL. A test posts the fields that are on the page, as a
/// browser would.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel(["Receipts", "Statements"])]
public sealed class ReceiptItemProductsTests(PostgresApiFixture fixture) : TestFixture
{
    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task AnItemShowsItsProductAtThisShopAlsoAfterItsTextIsCorrected()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        await KnowAsync(home, "UIE BRUIN 1KG", "Onions");
        Guid receipt = await AddAsync(home, "Uie Bruin 2kg", "BREAD");

        IHtmlDocument page = await OpenAsync(home, receipt);
        IHtmlDocument corrected = await RefreshAsync(home, receipt, ReceiptFields.Of(page).With("item-text", 1, "UIE BRUIN"), "item");
        IHtmlDocument elsewhere = await OpenAsync(home, await AddAtAsync(home, "Spar", "UIE BRUIN 1KG"));

        Products(page).ShouldBe(["Onions, item 1", "What is it?, item 2"]);
        page.FindByTestId("receipt-item-choices").ShouldBeNull();
        corrected.GetElementById("item-product-1-label")!.TextContent.ShouldBe("Onions");
        corrected.FindByTestId("receipt-items").ShouldBeNull();
        Products(elsewhere).ShouldBe(["What is it?, item 1"]);
    }

    [Test]
    public async Task ClosingTheChoicesChangesNothing()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid receipt = await AddAsync(home, "BREAD", "MILK");
        ReceiptFields before = ReceiptFields.Of(await OpenAsync(home, receipt));

        IHtmlDocument opened = await RefreshAsync(home, receipt, before, "items-product-1");
        IHtmlDocument closed = await RefreshAsync(home, receipt, ReceiptFields.Of(opened), "items-close");

        IElement item = opened.QuerySelectorAll("[data-testid='receipt-item']")[1];
        item.ByTestId("receipt-item-search").HasAttribute("autofocus").ShouldBeTrue();
        item.ByTestId("receipt-item-product").GetAttribute("aria-expanded").ShouldBe("true");
        opened.QuerySelectorAll("[data-testid='receipt-item-choices']").Length.ShouldBe(1);
        opened.FindByTestId("receipt-item-no-answer").ShouldBeNull();
        Sorted(ReceiptFields.Of(closed)).ShouldBe(Sorted(before));
        closed.QuerySelectorAll("[data-testid='receipt-item-product']")[1].HasAttribute("autofocus").ShouldBeTrue();
    }

    [Test]
    public async Task ANewProductWithANewGroupCanBePickedForAnotherItemAndIsSaved()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        string group = $"Fire {Guid.NewGuid():N}";
        Guid receipt = await AddAsync(home, "WOOD", "LOGS", "COAL");

        IHtmlDocument typing = await RefreshAsync(home, receipt, await OpenItemAsync(home, receipt, 0), "items-new");
        IHtmlDocument first = await RefreshAsync(home, receipt, ReceiptFields.Of(typing).With("name", 0, " Braai wood ").With("new-group", 0, group), "items-use-new");
        IHtmlDocument second = await RefreshAsync(home, receipt, ReceiptFields.Of(first), "items-product-1");
        IHtmlDocument found = await SearchAsync(home, receipt, ReceiptFields.Of(second), "BRAAI");
        string pick = second.ByTestId("purchases-product").GetAttribute("value")!;
        IHtmlDocument picked = await RefreshAsync(home, receipt, ReceiptFields.Of(second), "items-pick", ("product", pick));
        IHtmlDocument third = await RefreshAsync(home, receipt, ReceiptFields.Of(await RefreshAsync(home, receipt, ReceiptFields.Of(picked), "items-product-2")), "items-new");
        IHtmlDocument grouped = await RefreshAsync(home, receipt, ReceiptFields.Of(third).With("name", 0, "Charcoal").With("group", 0, $"new:{group}"), "items-use-new");
        HttpResponseMessage saved = await SaveAsync(home, receipt, ReceiptFields.Of(grouped));

        typing.ByTestId("purchases-new-name").HasAttribute("autofocus").ShouldBeTrue();
        found.ByTestId("purchases-product").TextContent.ShouldContain("Braai wood");
        third.QuerySelectorAll("[data-testid='purchases-new-group'] option").Select(option => option.TextContent).ShouldContain(group);
        Products(grouped).ShouldBe(["Braai wood, item 1", "Braai wood, item 2", "Charcoal, item 3"]);
        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent, await saved.Content.ReadAsStringAsync(Cancellation));
        List<Product> products = await WithAsync(home, context => context.Products.AsNoTracking().OrderBy(product => product.Name).ToListAsync(Cancellation));
        products.Select(product => product.Name).ShouldBe(["Braai wood", "Charcoal"]);
        ProductGroup made = await WithAsync(home, context => context.ProductGroups.AsNoTracking().SingleAsync(made => made.Name == group, Cancellation));
        products.ShouldAllBe(product => product.GroupId == made.Id);
    }

    [Test]
    public async Task ASearchFindsAProductAndTheChoiceStaysWithACorrectedText()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        await KnowAsync(home, "UIE", "Onions");
        Guid receipt = await AddAsync(home, "0NIONS", "BAG");

        ReceiptFields open = await OpenItemAsync(home, receipt, 0);
        string onions = (await SearchAsync(home, receipt, open, "oni")).ByTestId("purchases-product").GetAttribute("value")!;
        IHtmlDocument picked = await RefreshAsync(home, receipt, open, "items-pick", ("product", onions));
        IHtmlDocument typed = await RefreshAsync(home, receipt, ReceiptFields.Of(picked).With("item-text", 0, "ONIONS"), "item");
        IHtmlDocument bag = await RefreshAsync(home, receipt, ReceiptFields.Of(picked).With("item-text", 0, "ONIONS"), "items-product-1");
        IHtmlDocument done = await RefreshAsync(home, receipt, ReceiptFields.Of(bag), "items-not-a-product");
        await SaveAsync(home, receipt, ReceiptFields.Of(done));

        typed.GetElementById("item-product-0-label")!.TextContent.ShouldBe("Onions");
        Products(done).ShouldBe(["Onions, item 1", "Not a product, item 2"]);
        (await WithAsync(home, context => context.Spellings.AsNoTracking().ToListAsync(Cancellation)))
            .Select(spelling => (spelling.Text.Value, spelling.ProductId is null)).ShouldBe([("UIE", false), ("ONIONS", false), ("BAG", true)], ignoreOrder: true);
    }

    [Test]
    public async Task AChoiceCanBeClearedAndComesBackWithARemovedItem()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid receipt = await AddAsync(home, "BAG", "MILK");
        IHtmlDocument chosen = await RefreshAsync(home, receipt, await OpenItemAsync(home, receipt, 0), "items-not-a-product");

        IHtmlDocument removed = await RefreshAsync(home, receipt, ReceiptFields.Of(chosen), "items-remove-0");
        IHtmlDocument undone = await RefreshAsync(home, receipt, ReceiptFields.Of(removed), "items-undo");
        IHtmlDocument opened = await RefreshAsync(home, receipt, ReceiptFields.Of(undone), "items-product-0");
        IHtmlDocument cleared = await RefreshAsync(home, receipt, ReceiptFields.Of(opened), "items-no-answer");

        Products(removed).ShouldBe(["What is it?, item 1"]);
        Products(undone).ShouldBe(["Not a product, item 1", "What is it?, item 2"]);
        Products(cleared).ShouldBe(["What is it?, item 1", "What is it?, item 2"]);
    }

    [Test]
    public async Task ANewProductThatCantBeUsedSaysWhyAndStopsSaving()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid receipt = await AddAsync(home, "WOOD");
        ReceiptFields typing = ReceiptFields.Of(await RefreshAsync(home, receipt, await OpenItemAsync(home, receipt, 0), "items-new"));

        IHtmlDocument nameless = await RefreshAsync(home, receipt, typing, "items-use-new");
        HttpResponseMessage refused = await SaveAsync(home, receipt, typing.With("name", 0, "Wood").With("new-group", 0, new string('x', 200)));
        IHtmlDocument still = await refused.DocumentAsync();

        nameless.GetElementById("product-name-error")!.TextContent.ShouldContain("Give it a name");
        refused.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        still.GetElementById("product-new-group-error")!.TextContent.ShouldContain("Give the group a name");
        ((IHtmlInputElement)still.ByTestId("purchases-new-name")).Value.ShouldBe("Wood");
    }

    [Test]
    public async Task ANewProductThatIsTypedAndNotUsedYetIsSaved()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid receipt = await AddAsync(home, "WOOD");
        ReceiptFields typing = ReceiptFields.Of(await RefreshAsync(home, receipt, await OpenItemAsync(home, receipt, 0), "items-new"));

        HttpResponseMessage saved = await SaveAsync(home, receipt, typing.With("name", 0, "Braai wood"));

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await WithAsync(home, context => context.Products.AsNoTracking().SingleAsync(Cancellation))).Name.ShouldBe("Braai wood");
    }

    [Test]
    public async Task AProductThatIsGoneIsRefusedAtItsItemAndARefusedPaymentKeepsTheChoices()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid receipt = await AddAsync(home, "WOOD", "BAG");
        IHtmlDocument chosen = await RefreshAsync(home, receipt, await OpenItemAsync(home, receipt, 1), "items-not-a-product");
        ReceiptFields fields = ReceiptFields.Of(chosen);

        HttpResponseMessage gone = await SaveAsync(home, receipt, fields.With("item-answer", 0, $$"""{"productId":"{{Guid.NewGuid()}}"}"""));
        HttpResponseMessage noDate = await SaveAsync(home, receipt, fields.With("date", 0, string.Empty));
        HttpResponseMessage nonsense = await SaveAsync(home, receipt, fields.With("item-answer", 0, "{nonsense").With("date", 0, string.Empty));

        IHtmlDocument refused = await gone.DocumentAsync();
        gone.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        refused.ByTestId("error-item-product-0").TextContent.ShouldBe("That product isn't there any more. Choose another one.");
        refused.QuerySelectorAll("[name='item-answer']").Last().GetAttribute("value").ShouldBe("""{"notAProduct":true}""");
        noDate.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await noDate.DocumentAsync()).GetElementById("item-product-1-label")!.TextContent.ShouldBe("Not a product");
        nonsense.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await WithAsync(home, context => context.Spellings.CountAsync(Cancellation))).ShouldBe(0);
    }

    [Test]
    public async Task AReceiptWithAsManyItemsAsItCanHaveIsSaved()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid receipt = await AddAsync(home, [.. Enumerable.Range(1, CheckedItems.MaxItems).Select(number => $"ITEM {number}")]);
        ReceiptFields fields = ReceiptFields.Of(await OpenAsync(home, receipt));
        KeyValuePair<string, string>[] discounts =
            [.. Enumerable.Range(0, CheckedItems.MaxItems).SelectMany(_ => new[] { KeyValuePair.Create("discount-text", string.Empty), KeyValuePair.Create("discount-amount", string.Empty) })];

        HttpResponseMessage saved = await SaveAsync(home, receipt, new([.. fields.All, .. discounts]));

        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Test]
    public async Task AMemberWhoCanOnlyLookSeesNoProducts()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid receipt = await AddAsync(home, "WOOD");
        ReceiptFields fields = ReceiptFields.Of(await OpenAsync(home, receipt));
        await using PostgresTestWebApplicationFactory readers = fixture.CreateFactory(new Dictionary<string, string?> { ["Features:Budget"] = "true" }, role: "Menlo.Reader");
        HttpClient reader = await readers.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        IHtmlDocument page = await (await reader.GetAsync(Page(home, receipt), Cancellation)).DocumentAsync();
        HttpResponseMessage search = await reader.HtmxAsync(HttpMethod.Post, $"{Page(home, receipt)}/products", fields.Posted());
        HttpResponseMessage saved = await reader.HtmxAsync(
            HttpMethod.Post, $"{Page(home, receipt)}/payment", fields.With("item-answer", 0, """{"notAProduct":true}""").Posted());

        page.ByTestId("receipt-item").ShouldNotBeNull();
        page.FindByTestId("receipt-item-product").ShouldBeNull();
        search.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        saved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await WithAsync(home, context => context.Spellings.CountAsync(Cancellation))).ShouldBe(0);
    }

    private static string Page(StatementHousehold home, Guid receipt) => $"/receipts/{home.Year}/{receipt}";

    private static Task<Guid> AddAsync(StatementHousehold home, params string[] texts) => AddAtAsync(home, "Pick n Pay", texts);

    private static Task<Guid> AddAtAsync(StatementHousehold home, string shop, params string[] texts) => ReadReceipts.AddAsync(
        home.Services,
        home.Year,
        home.Member,
        ReadReceipts.Reading(home.Year, 10m * texts.Length, [.. texts.Select(text => ((string?)text, (decimal?)10m, (Guid?)home.Groceries))]) with { Merchant = shop });

    // Makes a text at Pick n Pay known
    private static async Task KnowAsync(StatementHousehold home, string text, string product)
    {
        Guid purchase = await home.BuyAsync(1, "Pick n Pay", (text, 10m));
        using IServiceScope scope = home.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<ItemSorting>().AnswerAsync(new PurchasedItemId(new PurchaseId(purchase), 1), new NewProduct(product), Cancellation))
            .IsSuccess.ShouldBeTrue();
    }

    private static async Task<IHtmlDocument> OpenAsync(StatementHousehold home, Guid receipt) =>
        await (await home.Client.GetAsync(Page(home, receipt), Cancellation)).DocumentAsync();

    private static async Task<ReceiptFields> OpenItemAsync(StatementHousehold home, Guid receipt, int index) =>
        ReceiptFields.Of(await RefreshAsync(home, receipt, ReceiptFields.Of(await OpenAsync(home, receipt)), $"items-product-{index}"));

    private static async Task<IHtmlDocument> RefreshAsync(
        StatementHousehold home,
        Guid receipt,
        ReceiptFields fields,
        string changed,
        params (string Name, string Value)[] more)
    {
        HttpResponseMessage response = await home.Client.HtmxAsync(
            HttpMethod.Post,
            $"{Page(home, receipt)}/refresh",
            fields.Posted([KeyValuePair.Create("changed", changed), .. more.Select(field => KeyValuePair.Create(field.Name, field.Value))]));
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.DocumentAsync();
    }

    private static async Task<IHtmlDocument> SearchAsync(StatementHousehold home, Guid receipt, ReceiptFields fields, string text) =>
        await (await home.Client.HtmxAsync(HttpMethod.Post, $"{Page(home, receipt)}/products", fields.Posted(KeyValuePair.Create("q", text)))).DocumentAsync();

    private static Task<HttpResponseMessage> SaveAsync(StatementHousehold home, Guid receipt, ReceiptFields fields) =>
        home.Client.HtmxAsync(HttpMethod.Post, $"{Page(home, receipt)}/payment", fields.Posted());

    private static string[] Products(IHtmlDocument page) =>
        [.. page.QuerySelectorAll("[data-testid='receipt-item-product']").Select(button => button.TextContent.Trim())];

    private static string[] Sorted(ReceiptFields fields) =>
        [.. fields.All.Where(field => field.Key != "date-year").Select(field => $"{field.Key}={field.Value}").Order()];

    private static async Task<T> WithAsync<T>(StatementHousehold home, Func<IPurchaseContext, Task<T>> act)
    {
        using IServiceScope scope = home.Services.CreateScope();
        return await act(scope.ServiceProvider.GetRequiredService<IPurchaseContext>());
    }
}
