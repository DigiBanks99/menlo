using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Purchases;
using Menlo.Api.Tests.Statements;
using Menlo.Application.Purchases;
using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using System.Diagnostics;
using System.Net;

namespace Menlo.Api.Tests.Ui.Purchases;

/// <summary>
/// Finding products and correcting them, against PostgreSQL.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel(["Receipts", "Statements"])]
public sealed class ProductPagesTests(PostgresApiFixture fixture)
{
    private const string Spar = "Spar";
    private const string PickNPay = "Pick n Pay";

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task AProductIsFoundByItsNameOrByATextOfAReceipt()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid purchase = await home.BuyAsync(1, PickNPay, ("UIE BRUIN 1KG", 10m), ("SPRING UIE", 10m), ("100% JUICE", 10m), ("TIP", 10m));
        await SortAsync(home, purchase, 1, "Onions", "Vegetables");
        await SortAsync(home, purchase, 2, "Spring onions");
        await SortAsync(home, purchase, 3, "Juice");
        await home.Client.HtmxAsync(HttpMethod.Post, $"/purchases/items/{purchase}-4/answer", [new("answer", "not-a-product")]);

        (await FoundAsync("onions")).ShouldBe(["Onions / Vegetables", "Spring onions"]);
        (await FoundAsync("RING")).ShouldBe(["Spring onions"]);
        (await FoundAsync("uie bruin 2kg")).ShouldBe(["Onions / UIE BRUIN / Vegetables"]);
        (await FoundAsync("0% j")).ShouldBe(["Juice / 100% JUICE"]);
        (await FoundAsync("tip")).ShouldBeEmpty();
        IHtmlDocument none = await home.PageAsync("/purchases?q=%25x");
        Text(none, "purchases-found-message").ShouldBe("No product has this in its name or on a receipt.");
        none.ByTestId("purchases-q").GetAttribute("value").ShouldBe("%x");

        async Task<string[]> FoundAsync(string text) =>
            [.. (await home.PageAsync($"/purchases?q={Uri.EscapeDataString(text)}")).QuerySelectorAll("[data-testid='purchases-found-product']")
                .Select(row => string.Join(" / ", row.QuerySelectorAll("[data-testid^='purchases-found-']").Select(Spaced)))];
    }

    [Test]
    public async Task TheGroupsAreTilesWithTheEmptyOnesLast()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid purchase = await home.BuyAsync(1, PickNPay, ("A", 10m), ("B", 10m), ("C", 10m));
        await SortAsync(home, purchase, 1, "Peas", "Vegetables");
        await SortAsync(home, purchase, 2, "Leeks", "Vegetables");

        IHtmlDocument before = await home.PageAsync("/purchases");
        await SortAsync(home, purchase, 3, "Tape");
        IHtmlDocument page = await home.PageAsync("/purchases");
        IHtmlDocument vegetables = await home.PageAsync(page.ByTestId("purchases-group").GetAttribute("href")!);
        IHtmlDocument without = await home.PageAsync("/purchases?group=none");
        IHtmlDocument gone = await home.PageAsync($"/purchases?group={Guid.NewGuid()}");

        Plain(before, "purchases-group").ShouldNotContain(tile => tile.StartsWith("No group yet", StringComparison.Ordinal));
        string[] tiles = Plain(page, "purchases-group");
        tiles[..2].ShouldBe(["Vegetables 2 products", "No group yet 1 product"]);
        tiles[2..].ShouldAllBe(tile => tile.EndsWith("No products", StringComparison.Ordinal));
        tiles.ShouldContain("Cleaning No products");
        Text(vegetables, "purchases-found-title").ShouldBe("Vegetables");
        Plain(vegetables, "purchases-found-name").ShouldBe(["Leeks", "Peas"]);
        Plain(without, "purchases-found-name").ShouldBe(["Tape"]);
        Text(gone, "purchases-found-title").ShouldBe("Browse by group");
    }

    [Test]
    public async Task EachPartOfThePageKeepsWhatTheOtherShows()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid purchase = await home.BuyAsync(1, PickNPay, ("A", 10m), ("B", 10m), ("C", 10m));
        string at = $"/purchases?item={purchase}-2&as=new&q=tape";

        HttpResponseMessage typed = await FromAsync(home, HttpMethod.Get, "/purchases?q=glue", at, target: "purchases-found", trigger: "purchases-q");
        HttpResponseMessage groups = await FromAsync(home, HttpMethod.Get, "/purchases", at, target: "purchases-found");
        HttpResponseMessage next = await FromAsync(home, HttpMethod.Get, $"/purchases?item={purchase}-3", at, target: "purchases-region");
        HttpResponseMessage reloaded = await FromAsync(home, HttpMethod.Get, at, at, target: "purchases-found", trigger: "purchases-found");
        HttpResponseMessage answered = await FromAsync(home, HttpMethod.Post, $"/purchases/items/{purchase}-2/answer", at, form: [new("name", "Tape")]);

        Replaced(typed).ShouldBe($"/purchases?item={purchase}-2&as=new&q=glue");
        Replaced(groups).ShouldBe($"/purchases?item={purchase}-2&as=new");
        Replaced(next).ShouldBe($"/purchases?item={purchase}-3&q=tape");
        Replaced(answered).ShouldBe($"/purchases?item={purchase}-3&q=tape");
        answered.Triggers().ShouldContain("purchases-changed");
        reloaded.Headers.Contains("HX-Replace-Url").ShouldBeFalse("it would bring back the item that was just sorted");
        IHtmlDocument whileTyping = await typed.DocumentAsync();
        whileTyping.FindByTestId("purchases-title").ShouldBeNull("only the products were asked for");
        whileTyping.ByTestId("purchases-found-title").HasAttribute("autofocus").ShouldBeFalse();
        (await groups.DocumentAsync()).ByTestId("purchases-found-title").HasAttribute("autofocus").ShouldBeTrue();

        static string Replaced(HttpResponseMessage response) => response.Headers.GetValues("HX-Replace-Url").ShouldHaveSingleItem();
    }

    [Test]
    public async Task AProductShowsEveryTimeItWasBoughtTenAtATime()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid first = await home.BuyAsync(1, PickNPay, ("UIE BRUIN 1KG", 24.99m));
        await SortAsync(home, first, 1, "Onions", "Vegetables");
        for (int day = 2; day <= 11; day++)
        {
            await home.BuyAsync(day, PickNPay, ("UIE BRUIN 2KG", 40m));
        }

        await home.ReturnAsync(12, PickNPay, ("UIE BRUIN 2KG", 40m));
        await MatchAsync(home);
        string url = ProductUrl(await ProductAsync(home, "Onions"));

        IHtmlDocument page = await home.PageAsync($"{url}?view=%2Fpurchases%3Fq%3Duie");
        IHtmlDocument older = await home.PageAsync(page.ByTestId("product-older").GetAttribute("href")!);
        IHtmlDocument last = await home.PageAsync($"{url}?page=99&view=https://example.com");

        Text(page, "product-name").ShouldBe("Onions");
        Text(page, "product-group").ShouldBe("Vegetables");
        Text(page, "product-bought").ShouldBe("Bought 11 times, returned once");
        page.ByTestId("product-back").GetAttribute("href").ShouldBe("/purchases?q=uie");
        Plain(page, "product-item-where").Length.ShouldBe(10);
        Plain(page, "product-item-where")[0].ShouldBe($"12 Mar {home.Year} · Pick n Pay");
        page.QuerySelectorAll("[data-testid='product-item']")[0].FindByTestId("product-item-returned").ShouldNotBeNull();
        Text(page, "product-items-shown").ShouldBe("1 to 10 of 12");
        page.FindByTestId("product-newer").ShouldBeNull();
        Plain(older, "product-item-text").ShouldBe(["UIE BRUIN 2KG", "UIE BRUIN 1KG"]);
        Plain(older, "product-item-size").ShouldBe(["2KG", "1KG"]);
        Plain(older, "product-item-price").ShouldBe(["R 40.00", "R 24.99"]);
        older.FindByTestId("product-older").ShouldBeNull();
        older.ByTestId("product-back").GetAttribute("href").ShouldBe("/purchases?q=uie");
        Text(last, "product-items-shown").ShouldBe("11 to 12 of 12");
        last.ByTestId("product-back").GetAttribute("href").ShouldBe("/purchases");
        Text(older, "product-spelling-text").ShouldBe("UIE BRUIN");
        Text(older, "product-spelling-where").ShouldBe("Pick n Pay · 12 items");
        await ItShouldCloseTheReceiptBackToThePage();
        (await home.Client.GetAsync(ProductUrl(ProductId.NewId()), Cancellation)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        async Task ItShouldCloseTheReceiptBackToThePage()
        {
            IHtmlDocument receipt = await home.PageAsync(older.QuerySelectorAll("[data-testid='product-item-receipt']")[1].GetAttribute("href")!);
            receipt.FindByTestId("purchase-receipt-item-marked").ShouldNotBeNull();
            receipt.ByTestId("purchase-receipt-close").GetAttribute("href").ShouldBe($"{url}?page=2&view=%2Fpurchases%3Fq%3Duie");
        }
    }

    [Test]
    public async Task ADiscountedItemShowsWhatWasPaid()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid purchase = await home.BuyAsync(1, null, ("COFFEE", 89.99m), (null, 5m));
        await SortAsync(home, purchase, 1, "Coffee");
        await ExecuteAsync($"UPDATE purchases.purchased_items SET discount = 20 WHERE purchase_id = '{purchase}' AND position = 1");

        IHtmlDocument page = await home.PageAsync(ProductUrl(await ProductAsync(home, "Coffee")));

        Text(page, "product-group").ShouldBe("No group yet");
        Text(page, "product-item-price").ShouldBe("R 69.99");
        Text(page, "product-item-full-price").ShouldBe("Full price R 89.99");
        Text(page, "product-item-where").ShouldEndWith("Shop not known");
        Text(page, "product-spelling-where").ShouldBe("Shop not known · 1 item");
    }

    [Test]
    public async Task ANameOfAnotherProductIsRefusedWithALinkToJoinThem()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid purchase = await home.BuyAsync(1, PickNPay, ("SRVT", 10m), ("SRVT 2", 10m), ("NAPKIN", 10m));
        await SortAsync(home, purchase, 1, "Serviettes");
        await SortAsync(home, purchase, 2, "Serviettes");
        await SortAsync(home, purchase, 3, "Paper napkins", "Cleaning");
        ProductId serviettes = await ProductAsync(home, "Serviettes");
        ProductId napkins = await ProductAsync(home, "Paper napkins");
        string url = ProductUrl(serviettes);

        HttpResponseMessage taken = await FromAsync(home, HttpMethod.Post, $"{url}/name", url, form: [new("name", " paper NAPKINS ")]);
        IHtmlDocument refused = await taken.DocumentAsync();
        HttpResponseMessage renamed = await FromAsync(home, HttpMethod.Post, $"{url}/name", url, form: [new("name", "SERVIETTES")]);
        IHtmlDocument product = await renamed.DocumentAsync();
        IHtmlDocument confirm = await (await FromAsync(home, HttpMethod.Get, refused.ByTestId("correction-join-instead").GetAttribute("hx-get")!, url, target: "correction")).DocumentAsync();
        HttpResponseMessage joined = await FromAsync(home, HttpMethod.Post, $"{url}/join", $"{url}?view=%2Fpurchases%3Fq%3Dserv", form: [new("product", confirm.QuerySelector("input[name='product']")!.GetAttribute("value")!)]);
        HttpResponseMessage again = await FromAsync(home, HttpMethod.Post, $"{url}/join", url, form: [new("product", napkins.ToString())]);

        taken.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        Text(refused, "error-correction-name").ShouldBe("You already have Paper napkins.");
        Text(product, "product-name").ShouldBe("SERVIETTES");
        product.Title.ShouldBe("SERVIETTES · Menlo");
        renamed.Headers.GetValues("HX-Retarget").ShouldBe(["#product"]);
        confirm.FindByTestId("correction-panel").ShouldBeNull("the panel is open already");
        Text(confirm, "correction-question").ShouldBe("Join SERVIETTES with Paper napkins?");
        Text(confirm, "correction-afterwards").ShouldBe("2 items and 2 texts go to Paper napkins. SERVIETTES disappears.");
        joined.Headers.GetValues("HX-Location").Single().ShouldContain($"{ProductUrl(napkins)}?view=");
        IHtmlDocument page = await home.PageAsync(ProductUrl(napkins));
        Text(page, "product-bought").ShouldBe("Bought 3 times");
        Text(page, "product-group").ShouldBe("Cleaning");
        Plain(page, "product-spelling-text").ShouldBe(["NAPKIN", "SRVT", "SRVT 2"]);
        (await home.Client.GetAsync(url, Cancellation)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        again.Triggers().ShouldContain("This has changed since you opened it.");
    }

    [Test]
    public async Task AProductCanNotBeJoinedWithItselfOrOneThatIsGone()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid purchase = await home.BuyAsync(1, PickNPay, ("A", 10m), ("B", 10m));
        await SortAsync(home, purchase, 1, "Peas");
        ProductId peas = await ProductAsync(home, "Peas");
        string join = $"{ProductUrl(peas)}/join";

        IHtmlDocument alone = await (await home.Client.HtmxAsync(HttpMethod.Get, join)).DocumentAsync();
        await SortAsync(home, purchase, 2, "Leeks");
        IHtmlDocument pick = await (await home.Client.HtmxAsync(HttpMethod.Get, $"{join}?product={peas}")).DocumentAsync();

        Text(alone, "purchases-products-message").ShouldBe("There is no other product yet.");
        pick.FindByTestId("correction-panel").ShouldNotBeNull();
        Plain(pick, "purchases-product").ShouldBe(["Leeks"]);
        (await home.Client.HtmxAsync(HttpMethod.Post, join, [new("product", peas.ToString())])).Triggers().ShouldContain("joined with itself");
        (await home.Client.HtmxAsync(HttpMethod.Post, join, [new("product", Guid.NewGuid().ToString())])).Triggers().ShouldContain("there any more. Choose another one.");
        (await home.Client.HtmxAsync(HttpMethod.Post, join, [])).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await WithAsync(home, context => context.Products.CountAsync(Cancellation))).ShouldBe(2);
    }

    [Test]
    public async Task AMovedSpellingCountsForNewReceiptsAndLeavesItemsMovedByHand()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid purchase = await home.BuyAsync(1, PickNPay, ("TOM SAUCE", 10m), ("TOM SAUCE 2L", 10m), ("PEAS", 10m), ("JAM", 10m));
        await SortAsync(home, purchase, 1, "Tomato jam");
        await SortAsync(home, purchase, 3, "Peas");
        await SortAsync(home, purchase, 4, "Tomato sauce");
        ProductId jam = await ProductAsync(home, "Tomato jam");
        ProductId sauce = await ProductAsync(home, "Tomato sauce");
        ProductId peas = await ProductAsync(home, "Peas");
        string url = ProductUrl(jam);
        IHtmlDocument page = await home.PageAsync(url);
        string moveItem = page.QuerySelectorAll("[data-testid='product-item-move']")[1].GetAttribute("hx-get")!;
        string moveText = page.ByTestId("product-spelling-move").GetAttribute("hx-get")!;

        IHtmlDocument itemPanel = await (await home.Client.HtmxAsync(HttpMethod.Get, moveItem)).DocumentAsync();
        HttpResponseMessage byHand = await FromAsync(home, HttpMethod.Post, moveItem, url, form: [new("product", peas.ToString())]);
        IHtmlDocument textPanel = await (await home.Client.HtmxAsync(HttpMethod.Get, moveText)).DocumentAsync();
        HttpResponseMessage moved = await FromAsync(home, HttpMethod.Post, moveText, url, form: [new("product", sauce.ToString())]);
        Guid later = await home.BuyAsync(2, PickNPay, ("Tom Sauce 1L", 10m));
        await MatchAsync(home);

        moveItem.ShouldBe($"/purchases/items/{purchase}-2/move");
        Text(itemPanel, "correction-title").ShouldBe("TOM SAUCE 2L");
        Plain(itemPanel, "purchases-product").ShouldBe(["Peas", "Tomato sauce"]);
        itemPanel.FindByTestId("correction-not-a-product").ShouldNotBeNull();
        byHand.Triggers().ShouldContain("The item was moved to Peas.");
        IHtmlDocument left = await byHand.DocumentAsync();
        Plain(left, "product-item-text").ShouldBe(["TOM SAUCE"]);
        left.ByTestId("product-items-title").HasAttribute("autofocus").ShouldBeTrue();
        Text(textPanel, "correction-afterwards").ShouldStartWith("1 item with this text goes along,");
        textPanel.FindByTestId("correction-not-a-product").ShouldBeNull();
        moved.Triggers().ShouldContain("TOM SAUCE is now Tomato sauce, 1 item.");
        (await ProductsOnAsync(home, purchase)).ShouldBe(["Tomato sauce", "Peas", "Peas", "Tomato sauce"]);
        (await ProductsOnAsync(home, later)).ShouldBe(["Tomato sauce"]);
        IHtmlDocument empty = await home.PageAsync(url);
        Text(empty, "product-bought").ShouldBe("Not bought yet");
        empty.FindByTestId("product-no-items").ShouldNotBeNull();
        Plain(await home.PageAsync("/purchases?q=tomato"), "purchases-found-name").ShouldContain("Tomato jam", "a product without items stays");
    }

    [Test]
    public async Task AnItemCanBeMovedToNotAProductButAnUnsortedOneCanNot()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid purchase = await home.BuyAsync(1, PickNPay, ("BAG", 10m), ("BREAD", 10m));
        await SortAsync(home, purchase, 1, "Bags");
        string move = $"/purchases/items/{purchase}-1/move";

        (await home.Client.HtmxAsync(HttpMethod.Post, move, [new("answer", "not-a-product")])).Triggers().ShouldContain("The item was moved to Not a product.");
        (await home.Client.HtmxAsync(HttpMethod.Post, move, [new("answer", "not-a-product")])).Triggers().ShouldContain("It is there already.");
        (await home.Client.HtmxAsync(HttpMethod.Post, move, [])).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await home.Client.HtmxAsync(HttpMethod.Post, $"/purchases/items/{purchase}-2/move", [new("answer", "not-a-product")])).Triggers().ShouldContain("This has changed");
        (await home.Client.HtmxAsync(HttpMethod.Get, $"/purchases/items/{purchase}-2/move")).Triggers().ShouldContain("This has changed");

        (await ProductsOnAsync(home, purchase)).ShouldBe(["Not a product", "Not sorted"]);
    }

    [Test]
    public async Task UndoAfterACorrectionRemovesNothingThatWasThere()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid purchase = await home.BuyAsync(1, PickNPay, ("A", 10m));
        string typed = UniqueName("Typed");
        string there = UniqueName("There");
        await home.Client.HtmxAsync(HttpMethod.Post, "/purchases/groups", [new("name", there)]);
        IHtmlDocument answered = await (await home.Client.HtmxAsync(HttpMethod.Post, $"/purchases/items/{purchase}-1/answer", [new("name", "Peas"), new("new-group", typed)])).DocumentAsync();
        IElement undo = answered.ByTestId("purchases-undo");
        string url = ProductUrl(await ProductAsync(home, "Peas"));

        HttpResponseMessage changed = await FromAsync(home, HttpMethod.Post, $"{url}/group", url, form: [new("group", await GroupAsync(home, there))]);
        await home.Client.HtmxAsync(HttpMethod.Post, undo.GetAttribute("hx-post")!, [new("spelling", undo.GetAttribute("hx-vals")!.Split('"')[3])]);

        Text(await changed.DocumentAsync(), "product-group").ShouldBe(there);
        string[] groups = await WithAsync(home, context => context.ProductGroups.Select(group => group.Name).ToArrayAsync(Cancellation));
        groups.ShouldContain(there);
        groups.ShouldContain(typed);
        (await WithAsync(home, context => context.Products.CountAsync(Cancellation))).ShouldBe(0);
    }

    [Test]
    public async Task GroupsAreAddedRenamedAndJoined()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid purchase = await home.BuyAsync(1, PickNPay, ("A", 10m), ("B", 10m));
        string frozen = UniqueName("Frozen");
        string cold = UniqueName("Cold");

        HttpResponseMessage added = await home.Client.HtmxAsync(HttpMethod.Post, "/purchases/groups", [new("name", $" {frozen} ")]);
        HttpResponseMessage twice = await home.Client.HtmxAsync(HttpMethod.Post, "/purchases/groups", [new("name", frozen.ToUpperInvariant())]);
        HttpResponseMessage blank = await home.Client.HtmxAsync(HttpMethod.Post, "/purchases/groups", [new("name", " ")]);
        await home.Client.HtmxAsync(HttpMethod.Post, "/purchases/groups", [new("name", cold)]);
        await SortAsync(home, purchase, 1, "Peas", frozen);
        await SortAsync(home, purchase, 2, "Chips", frozen);
        string group = $"/purchases/groups/{await GroupAsync(home, frozen)}";
        string coldId = await GroupAsync(home, cold);
        IHtmlDocument taken = await (await home.Client.HtmxAsync(HttpMethod.Post, $"{group}/name", [new("name", cold)])).DocumentAsync();
        HttpResponseMessage renamed = await home.Client.HtmxAsync(HttpMethod.Post, $"{group}/name", [new("name", $"{frozen} food")]);
        IHtmlDocument pick = await (await home.Client.HtmxAsync(HttpMethod.Get, $"{group}/join")).DocumentAsync();
        IHtmlDocument noneChosen = await (await home.Client.HtmxAsync(HttpMethod.Get, $"{group}/join?group=")).DocumentAsync();
        IHtmlDocument confirm = await (await home.Client.HtmxAsync(HttpMethod.Get, taken.ByTestId("correction-join-instead").GetAttribute("hx-get")!)).DocumentAsync();
        HttpResponseMessage joined = await home.Client.HtmxAsync(HttpMethod.Post, $"{group}/join", [new("group", coldId)]);

        added.Triggers().ShouldContain($"{frozen} was added.");
        twice.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        Text(await twice.DocumentAsync(), "error-new-group-name").ShouldBe($"You already have the group {frozen}.");
        Text(await blank.DocumentAsync(), "error-new-group-name").ShouldStartWith("Give the group a name");
        Text(taken, "error-correction-name").ShouldBe($"You already have the group {cold}.");
        renamed.Triggers().ShouldContain($"Renamed to {frozen} food.");
        pick.QuerySelectorAll("#correction-group option").Select(option => option.TextContent).ShouldNotContain($"{frozen} food");
        Text(noneChosen, "error-correction-group").ShouldBe("Choose a group.");
        Text(confirm, "correction-afterwards").ShouldBe($"2 products go to {cold}. {frozen} food disappears.");
        joined.Triggers().ShouldContain($"{frozen} food is now part of {cold}, 2 products.");
        string[] rows = Plain(await joined.DocumentAsync(), "product-groups-group");
        rows.ShouldContain(row => row.StartsWith($"{cold} 2 products", StringComparison.Ordinal));
        rows.ShouldNotContain(row => row.StartsWith(frozen, StringComparison.Ordinal));
        (await home.Client.HtmxAsync(HttpMethod.Post, $"{group}/join", [new("group", coldId)])).Triggers().ShouldContain("This has changed");
        (await home.Client.HtmxAsync(HttpMethod.Post, $"/purchases/groups/{coldId}/join", [new("group", coldId)])).Triggers().ShouldContain("joined with itself");
    }

    [Test]
    public async Task ChoosingNoGroupIsRefused()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid purchase = await home.BuyAsync(1, PickNPay, ("A", 10m));
        await SortAsync(home, purchase, 1, "Peas");
        string group = $"{ProductUrl(await ProductAsync(home, "Peas"))}/group";

        HttpResponseMessage none = await home.Client.HtmxAsync(HttpMethod.Post, group, [new("group", "")]);
        HttpResponseMessage gone = await home.Client.HtmxAsync(HttpMethod.Post, group, [new("group", Guid.NewGuid().ToString())]);

        none.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        Text(await none.DocumentAsync(), "error-correction-group").ShouldBe("Choose a group.");
        Text(await gone.DocumentAsync(), "error-correction-group").ShouldBe("That group isn't there any more. Choose another one.");
    }

    [Test]
    public async Task TheMonthsLineFollowsTheDateInSouthAfrica()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid first = await home.BuyAsync(1, PickNPay, ("A", 10m), ("B", 10m), ("C", 10m));
        await home.BuyAsync(31, PickNPay, ("A", 10m), (null, 10m));
        await SortAsync(home, first, 1, "Peas");
        await home.BuyAsync(30, PickNPay, ("A", 10m));
        await MatchAsync(home);
        await home.Client.HtmxAsync(HttpMethod.Post, $"/purchases/items/{first}-2/answer", [new("answer", "not-a-product")]);
        DateTimeOffset march = new(home.Year, 3, 1, 0, 0, 0, TimeSpan.FromHours(2));

        (await LineAtAsync(march.AddSeconds(-1))).ShouldBeNull("February has no items");
        (await LineAtAsync(march)).ShouldBe("This month you sorted 3 of 6 items");
        (await LineAtAsync(march.AddMonths(1).AddSeconds(-1))).ShouldBe("This month you sorted 3 of 6 items");
        (await LineAtAsync(march.AddMonths(1))).ShouldBeNull("April has no items");

        async Task<string?> LineAtAsync(DateTimeOffset now)
        {
            await using PostgresTestWebApplicationFactory factory = StatementHosts.Create(fixture, keepStatements: true, now: now.ToUniversalTime());
            using HttpClient client = factory.CreateClient();
            IHtmlDocument page = await (await client.GetAsync("/purchases", Cancellation)).DocumentAsync();
            return page.FindByTestId("purchases-month") is { } line ? Spaced(line) : null;
        }
    }

    [Test]
    public async Task SomeoneWhoCanOnlyViewSeesProductsAndIsRefusedACorrection()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid purchase = await home.BuyAsync(1, PickNPay, ("A", 10m));
        await SortAsync(home, purchase, 1, "Peas", "Vegetables");
        string url = ProductUrl(await ProductAsync(home, "Peas"));
        string group = $"/purchases/groups/{await GroupAsync(home, "Vegetables")}";
        Guid spelling = await WithAsync(home, async context => (await context.Spellings.AsNoTracking().SingleAsync(Cancellation)).Id.Value);
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(new Dictionary<string, string?> { ["Features:Budget"] = "true" }, role: "Menlo.Reader");
        using HttpClient reader = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        IHtmlDocument page = await (await reader.GetAsync(url, Cancellation)).DocumentAsync();
        IHtmlDocument groups = await (await reader.GetAsync("/purchases/groups", Cancellation)).DocumentAsync();
        IHtmlDocument purchases = await (await reader.GetAsync("/purchases", Cancellation)).DocumentAsync();

        Text(page, "product-name").ShouldBe("Peas");
        page.QuerySelector("[data-testid='product'] button").ShouldBeNull();
        groups.QuerySelector("[data-testid='product-groups'] button").ShouldBeNull();
        purchases.FindByTestId("purchases-manage-groups").ShouldBeNull();
        foreach (string action in new[] { $"{url}/name", $"{url}/group", $"{url}/join", $"/purchases/spellings/{spelling}/move", $"/purchases/items/{purchase}-1/move", $"{group}/name", $"{group}/join" })
        {
            (await reader.HtmxAsync(HttpMethod.Get, action)).StatusCode.ShouldBe(HttpStatusCode.Forbidden, action);
            (await reader.HtmxAsync(HttpMethod.Post, action, [new("name", "X")])).StatusCode.ShouldBe(HttpStatusCode.Forbidden, action);
        }

        (await reader.HtmxAsync(HttpMethod.Post, "/purchases/groups", [new("name", "X")])).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Test]
    public async Task ThePagesAnswerWithinASecondWithYearsOfPurchases()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture, withBudget: false);
        await FillAsync();
        await home.PageAsync("/purchases");
        string product = ProductUrl(await ProductAsync(home, "Product 0007"));
        string group = await GroupAsync(home, "Vegetables");

        foreach (string url in new[] { "/purchases", "/purchases?q=product", "/purchases?q=text%20000", "/purchases?q=nothing%20like%20it", $"/purchases?group={group}", product })
        {
            Stopwatch watch = Stopwatch.StartNew();
            await home.PageAsync(url);
            watch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(1), url);
        }
    }

    // 1,000 products with 13 spellings each and 10,000 items, a tenth of them unsorted. The purchases have no payments, so
    // the checks between tables are off while they are added
    private Task FillAsync() => ExecuteAsync(
        """
        SET session_replication_role = replica;
        INSERT INTO purchases.products (id, name, group_id)
        SELECT md5('product' || p)::uuid, 'Product ' || lpad(p::text, 4, '0'), (SELECT id FROM purchases.product_groups ORDER BY name = 'Vegetables' DESC, name OFFSET p % 22 LIMIT 1)
        FROM generate_series(0, 999) p;
        INSERT INTO purchases.spellings (id, shop_key, text, product_id, added_product, added_group)
        SELECT md5('spelling' || s)::uuid, 'shop ' || chr(97 + s % 13), 'TEXT ' || lpad((s / 13)::text, 4, '0') || ' KIND ' || chr(65 + s % 13), md5('product' || s / 13)::uuid, false, false
        FROM generate_series(0, 12999) s;
        INSERT INTO purchases.purchases (id, payment_id, source, shop, shop_key, date, is_refund, total, created_at)
        SELECT md5('purchase' || p)::uuid, md5('payment' || p)::uuid, 'Receipt', 'Shop ' || chr(65 + p % 13), 'shop ' || chr(97 + p % 13), current_date - p, false, 200, now()
        FROM generate_series(0, 499) p;
        INSERT INTO purchases.purchased_items (purchase_id, position, text, price)
        SELECT md5('purchase' || i / 20)::uuid, i % 20 + 1,
               CASE WHEN i % 10 = 0 THEN 'UNKNOWN ' || i ELSE 'TEXT ' || lpad((i % 1000)::text, 4, '0') || ' KIND ' || chr(65 + i / 20 % 13) END, 10
        FROM generate_series(0, 9999) i;
        INSERT INTO purchases.item_matches (purchase_id, position, product_id, origin, spelling_id)
        SELECT md5('purchase' || i / 20)::uuid, i % 20 + 1, md5('product' || i % 1000)::uuid, 'KnownSpelling', md5('spelling' || (i % 1000) * 13 + i / 20 % 13)::uuid
        FROM generate_series(0, 9999) i WHERE i % 10 <> 0;
        SET session_replication_role = DEFAULT;
        ANALYZE;
        """);

    private async Task ExecuteAsync(string sql)
    {
        await using NpgsqlConnection connection = new(fixture.ConnectionString);
        await connection.OpenAsync(Cancellation);
        await using NpgsqlCommand command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(Cancellation);
    }

    private static async Task SortAsync(StatementHousehold home, Guid purchase, int position, string name, string? group = null) =>
        (await home.Client.HtmxAsync(
            HttpMethod.Post,
            $"/purchases/items/{purchase}-{position}/answer",
            [new("name", name), new("group", group is null ? string.Empty : await GroupAsync(home, group))])).StatusCode.ShouldBe(HttpStatusCode.OK);

    // What the worker does after a receipt is saved
    private static async Task MatchAsync(StatementHousehold home)
    {
        using IServiceScope scope = home.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ItemSorting>().MatchKnownAsync(Cancellation);
    }

    // A request that htmx sends from a page
    private static Task<HttpResponseMessage> FromAsync(
        StatementHousehold home,
        HttpMethod method,
        string url,
        string page,
        string? target = null,
        string? trigger = null,
        IEnumerable<KeyValuePair<string, string>>? form = null)
    {
        HttpRequestMessage request = new(method, url) { Content = form is null ? null : new FormUrlEncodedContent(form) };
        request.Headers.Add("HX-Request", "true");
        request.Headers.Add("HX-Current-URL", $"https://localhost{page}");
        foreach ((string name, string? value) in new[] { ("HX-Target", target), ("HX-Trigger", trigger) })
        {
            if (value is not null)
            {
                request.Headers.Add(name, value);
            }
        }

        return home.Client.SendAsync(request, Cancellation);
    }

    private static string ProductUrl(ProductId id) => $"/purchases/products/{id}";

    private static Task<ProductId> ProductAsync(StatementHousehold home, string name) =>
        WithAsync(home, async context => (await context.Products.AsNoTracking().SingleAsync(product => product.Name == name, Cancellation)).Id);

    private static Task<string> GroupAsync(StatementHousehold home, string name) =>
        WithAsync(home, async context => (await context.ProductGroups.AsNoTracking().SingleAsync(group => group.Name == name, Cancellation)).Id.ToString());

    private static async Task<string[]> ProductsOnAsync(StatementHousehold home, Guid purchase) =>
        Plain(await home.PageAsync($"/purchases/receipts/{purchase}"), "purchase-receipt-item-product");

    private static async Task<T> WithAsync<T>(StatementHousehold home, Func<IPurchaseContext, Task<T>> act)
    {
        using IServiceScope scope = home.Services.CreateScope();
        return await act(scope.ServiceProvider.GetRequiredService<IPurchaseContext>());
    }

    // Groups stay in the shared database, so each run names its own
    private static string UniqueName(string name) => $"{name} {Guid.NewGuid():N}";

    private static string Text(IHtmlDocument page, string testId) => Spaced(page.ByTestId(testId));

    private static string Spaced(IElement element) =>
        string.Join(' ', element.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string[] Plain(IParentNode page, string testId) =>
        [.. page.QuerySelectorAll($"[data-testid='{testId}']").Select(Spaced)];
}
