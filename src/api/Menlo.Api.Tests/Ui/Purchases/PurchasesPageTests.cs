using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Purchases;
using Menlo.Api.Tests.Statements;
using Menlo.Application.Purchases;
using Menlo.Lib.Purchases;
using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.Enums;
using Menlo.Lib.Purchases.ValueObjects;
using Menlo.Ui.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;

namespace Menlo.Api.Tests.Ui.Purchases;

/// <summary>
/// Sorting purchased items into products on the Purchases page, against PostgreSQL.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel(["Receipts", "Statements"])]
public sealed class PurchasesPageTests(PostgresApiFixture fixture)
{
    private const string Spar = "Spar";
    private const string PickNPay = "Pick n Pay";

    private static readonly Dictionary<string, string?> BudgetOn = new() { ["Features:Budget"] = "true" };

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task TheNewestItemIsOpenAndTheOthersAreBesideIt()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        await home.BuyAsync(1, PickNPay, ("PNP TOM PRSV 1KG", 60m), (null, 10m));
        Guid newest = await home.BuyAsync(5, PickNPay, ("Bread", null), ("Pnp Tom Prsv 450g", 34.99m));
        await home.BuyAsync(3, Spar, ("PNP TOM PRSV 450G", 30m));

        IHtmlDocument page = await home.PageAsync("/purchases");
        IHtmlDocument jam = await home.PageAsync($"/purchases?item={newest}-2");
        IHtmlDocument unknown = await home.PageAsync($"/purchases?item={Guid.NewGuid()}-1");

        Text(page, "purchases-title").ShouldBe("3 items to sort");
        Text(page, "purchases-text").ShouldBe("Bread");
        Text(page, "purchases-price").ShouldBe("Price not read");
        Text(page, "purchases-count").ShouldBe("1 of 3");
        page.QuerySelectorAll("[data-testid='purchases-others'] a").Select(link => link.TextContent.Trim()).ShouldBe(
            ["Bread, Pick n Pay", "Pnp Tom Prsv 450g, Pick n Pay", "PNP TOM PRSV 450G, Spar"]);
        ItShouldShowWhatTheReceiptSays();
        Text(unknown, "purchases-text").ShouldBe("Bread");

        void ItShouldShowWhatTheReceiptSays()
        {
            Text(jam, "purchases-text").ShouldBe("Pnp Tom Prsv 450g");
            Text(jam, "purchases-bought").ShouldBe($"Pick n Pay · 5 Mar {home.Year} · 450g");
            Text(jam, "purchases-price").ShouldBe("R 34.99");
            Text(jam, "purchases-count").ShouldBe("2 of 3");
        }
    }

    [Test]
    public async Task AnAnswerSortsEveryItemWithThatTextAtThatShopAndNoOther()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid first = await home.BuyAsync(1, PickNPay, ("UIE BRUIN 1KG", 20m), ("UIE BRUIN 2KG", 30m));
        Guid second = await home.BuyAsync(2, PickNPay, ("Uie Bruin", 10m), ("Milk 2L", 40m));
        Guid elsewhere = await home.BuyAsync(3, Spar, ("UIE BRUIN 1KG", 20m));

        HttpResponseMessage response = await AnswerAsync(home, second, 1, ("name", " Onions "), ("group", await GroupAsync(home, "Vegetables")));
        IHtmlDocument region = await response.DocumentAsync();

        Text(region, "mnl-toast").ShouldStartWith("Onions, 3 items");
        region.ByTestId("purchases-title").HasAttribute("autofocus").ShouldBeTrue();
        Text(region, "purchases-title").ShouldBe("2 items to sort");
        Text(region, "purchases-text").ShouldBe("Milk 2L");
        response.Headers.GetValues("HX-Replace-Url").ShouldBe([$"/purchases?item={second}-2"]);
        (await ProductsOnAsync(home, first)).ShouldBe(["Onions", "Onions"]);
        (await ProductsOnAsync(home, second)).ShouldBe(["Onions", "Not sorted"]);
        (await ProductsOnAsync(home, elsewhere)).ShouldBe(["Not sorted"]);
        (await MatchesAsync(home)).ShouldAllBe(match => match.Origin == MatchOrigin.Answer);
        (await WithAsync(home, context => context.Spellings.AsNoTracking().SingleAsync(Cancellation))).ShouldSatisfyAllConditions(
            spelling => spelling.Text.Value.ShouldBe("UIE BRUIN"),
            spelling => spelling.CreatedAt.ShouldNotBeNull());
    }

    [Test]
    public async Task TheWorkerSortsKnownTextsOfNewReceiptsWithoutAQuestion()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture, matchItems: true);
        Guid first = await home.BuyAsync(1, PickNPay, ("MILK 2L", 50m));
        await AnswerAsync(home, first, 1, ("name", "Milk"));

        Guid later = await home.BuyAsync(2, PickNPay, ("Milk 1L", 25m), ("BREAD", 25m));

        await EventuallyAsync(async () => (await MatchesAsync(home)).Count == 2);
        (await ProductsOnAsync(home, later)).ShouldBe(["Milk", "Not sorted"]);
        (await MatchesAsync(home)).Select(match => match.Origin).ShouldBe([MatchOrigin.Answer, MatchOrigin.KnownSpelling], ignoreOrder: true);
        Text(await home.PageAsync("/purchases"), "purchases-title").ShouldBe("1 item to sort");
    }

    [Test]
    public async Task ItemsFromBeforeTheWorkerRanAreMatchedWhenMenloStarts()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid before = await home.BuyAsync(1, PickNPay, ("MILK 2L", 25m), ("BREAD", 25m), (null, 5m));
        await WithAsync(home, async context =>
        {
            Product milk = Product.Create("Milk", null).Value;
            context.Products.Add(milk);
            context.Spellings.Add(Spelling.Of(SpellingKey.Of(Lib.Statements.ValueObjects.MerchantKey.Of(PickNPay), "milk 1L"), milk.Id));
            return await context.SaveChangesAsync(Cancellation);
        });
        Text(await home.PageAsync("/purchases"), "purchases-title").ShouldBe("1 item to sort");

        await using PostgresTestWebApplicationFactory restarted = new()
        {
            MenloConnectionString = fixture.ConnectionString,
            SkipMigration = true,
            RunItemMatchingWorker = true,
            ConfigurationOverrides = BudgetOn
        };
        _ = restarted.CreateClient();

        await EventuallyAsync(async () => (await MatchesAsync(home)).Count == 1);
        IHtmlDocument receipt = await home.PageAsync($"/purchases/receipts/{before}");
        Plain(receipt, "purchase-receipt-item-product").ShouldBe(["Milk", "Not sorted"]);
        Plain(receipt, "purchase-receipt-item-text").ShouldBe(["MILK 2L", "BREAD", "Text not read"]);
    }

    [Test]
    public async Task UndoTakesBackTheAnswerAndOnlyWhatCameWithIt()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid purchase = await home.BuyAsync(1, PickNPay, ("MILK 2L", 10m), ("MELK 2L", 10m), ("RUSKS", 10m), ("BEANS", 10m));
        string group = UniqueName("Breakfast");

        IHtmlDocument milk = await AnsweredAsync(home, purchase, 1, ("name", "Milk"), ("new-group", group));
        IHtmlDocument melk = await AnsweredAsync(home, purchase, 2, ("product", (await ProductAsync(home, "Milk"))!.Id.ToString()));
        IHtmlDocument rusks = await AnsweredAsync(home, purchase, 3, ("name", "Rusks"), ("group", await GroupAsync(home, group)));

        await UndoAsync(home, milk);
        (await ProductAsync(home, "Milk")).ShouldNotBeNull("another answer uses it");
        (await ProductsOnAsync(home, purchase)).ShouldBe(["Not sorted", "Milk", "Rusks", "Not sorted"]);

        IHtmlDocument again = await AnsweredAsync(home, purchase, 4, ("name", "Beans"), ("new-group", $"{group} two"));
        IHtmlDocument undone = await UndoAsync(home, again);
        Text(undone, "purchases-text").ShouldBe("BEANS");
        undone.FindByTestId("purchases-undo").ShouldBeNull();
        (await ProductAsync(home, "Beans")).ShouldBeNull();
        (await GroupsAsync(home)).ShouldNotContain($"{group} two");

        await UndoAsync(home, rusks);
        (await ProductAsync(home, "Rusks")).ShouldBeNull();
        (await GroupsAsync(home)).ShouldContain(group, "it was there before Rusks");

        await UndoAsync(home, melk);
        (await ProductAsync(home, "Milk")).ShouldNotBeNull("it was there before the answer");
        (await MatchesAsync(home)).ShouldBeEmpty();

        HttpResponseMessage twice = await home.Client.HtmxAsync(HttpMethod.Post, UndoUrl(melk), [SpellingOf(melk)]);
        twice.Triggers().ShouldContain("This has changed since you opened it.");
    }

    [Test]
    public async Task ANameThatExistsAlreadyUsesWhatIsThereAndSaysSo()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid purchase = await home.BuyAsync(1, PickNPay, ("A", 10m), ("B", 10m), ("C", 10m));

        Text(await AnsweredAsync(home, purchase, 1, ("name", "Onions"), ("new-group", "vegetables")), "mnl-toast")
            .ShouldStartWith("Onions, 1 item. You already had the group Vegetables, so it was used.");
        Text(await AnsweredAsync(home, purchase, 2, ("name", "ONIONS"), ("new-group", UniqueName("Unused"))), "mnl-toast")
            .ShouldStartWith("Onions, 1 item. You already had Onions, so it was used.");

        (await WithAsync(home, context => context.Products.CountAsync(Cancellation))).ShouldBe(1);
        (await GroupsAsync(home)).ShouldNotContain(name => name.StartsWith("Unused", StringComparison.Ordinal));
        (await GroupsAsync(home)).Count(name => name.Equals("vegetables", StringComparison.OrdinalIgnoreCase)).ShouldBe(1);
    }

    [Test]
    public async Task NotAProductIsNotAskedAgainAndTheReceiptStillAddsUp()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid purchase = await home.BuyAsync(1, PickNPay, ("TIP", 10m), ("Bread", 40m));

        Text(await AnsweredAsync(home, purchase, 1, ("answer", "not-a-product")), "mnl-toast").ShouldStartWith("Not a product, 1 item");
        await home.BuyAsync(2, PickNPay, ("Tip", 5m));

        Text(await home.PageAsync("/purchases"), "purchases-title").ShouldBe("1 item to sort");
        IHtmlDocument receipt = await home.PageAsync($"/purchases/receipts/{purchase}");
        Plain(receipt, "purchase-receipt-item-product").ShouldBe(["Not a product", "Not sorted"]);
        Plain(receipt, "purchase-receipt-item-price").ShouldBe(["R 10.00", "R 40.00"]);
        Plain(receipt, "purchase-receipt-total").ShouldHaveSingleItem().ShouldEndWith("R 50.00");
    }

    [Test]
    public async Task NotNowPutsAnItemBehindTheOthersForEveryone()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid purchase = await home.BuyAsync(1, PickNPay, ("A", 10m), ("B", 10m), ("C", 10m));

        Text(await NotNowAsync(1), "purchases-text").ShouldBe("B");
        (await OrderAsync()).ShouldBe(["B", "C", "A"]);
        Text(await NotNowAsync(1), "purchases-text").ShouldBe("B", "the last one stays last, so the first opens");
        await home.BuyAsync(9, PickNPay, ("A 1KG", 10m), ("D", 10m));

        (await OrderAsync()).ShouldBe(["D", "B", "C", "A 1KG"]);

        async Task<IHtmlDocument> NotNowAsync(int position) =>
            await (await home.Client.HtmxAsync(HttpMethod.Post, $"/purchases/items/{purchase}-{position}/not-now", [])).DocumentAsync();

        async Task<string[]> OrderAsync() =>
            [.. (await home.PageAsync("/purchases")).QuerySelectorAll("[data-testid='purchases-others'] a").Select(link => link.TextContent.Trim().Split(',')[0])];
    }

    [Test]
    public async Task OfTwoAnswersAtTheSameTimeTheFirstCounts()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        for (int round = 1; round <= 5; round++)
        {
            Guid purchase = await home.BuyAsync(round, PickNPay, ($"ROUND {(char)('A' + round)}", 10m));

            HttpResponseMessage[] responses = await Task.WhenAll(
                AnswerAsync(home, purchase, 1, ("name", $"Onions {round}")),
                AnswerAsync(home, purchase, 1, ("name", $"Leeks {round}")));

            responses.ShouldAllBe(response => response.StatusCode == HttpStatusCode.OK);
            string counted = (await ProductsOnAsync(home, purchase)).ShouldHaveSingleItem();
            responses.SelectMany(response => response.Headers.TryGetValues("HX-Trigger", out IEnumerable<string>? values) ? values : [])
                .Where(value => value.Contains(MnlToastMessage.EventName, StringComparison.Ordinal))
                .ShouldHaveSingleItem()
                .ShouldContain($"Already sorted as {counted}.");
        }

        (await WithAsync(home, context => context.Products.CountAsync(Cancellation))).ShouldBe(5, "the second answer leaves no product behind");
    }

    [Test]
    public async Task TwoMembersWhoAddTheSameProductAtTheSameTimeGetOne()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid purchase = await home.BuyAsync(1, PickNPay, ("A", 10m), ("B", 10m));

        await Task.WhenAll(AnswerAsync(home, purchase, 1, ("name", "Onions")), AnswerAsync(home, purchase, 2, ("name", "onions")));

        string[] products = await ProductsOnAsync(home, purchase);
        products.Distinct().ShouldHaveSingleItem().ShouldBe("onions", StringCompareShould.IgnoreCase);
        (await WithAsync(home, context => context.Products.CountAsync(Cancellation))).ShouldBe(1);
    }

    [Test]
    public async Task AFormThatCanNotBeSavedComesBackWithWhatWasTyped()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid purchase = await home.BuyAsync(1, PickNPay, ("A", 10m));
        string vegetables = await GroupAsync(home, "Vegetables");

        IHtmlDocument noName = await RefusedAsync(("name", " "), ("group", vegetables));
        IHtmlDocument both = await RefusedAsync(("name", "Onions"), ("group", vegetables), ("new-group", "Greens"));
        IHtmlDocument tooLong = await RefusedAsync(("name", "Onions"), ("new-group", new string('x', 101)));
        IHtmlDocument gone = await RefusedAsync(("name", "Onions"), ("group", Guid.NewGuid().ToString()));

        Text(noName, "error-product-name").ShouldBe("Give it a name of up to 100 characters.");
        noName.QuerySelector("#product-group option[selected]")!.TextContent.ShouldBe("Vegetables");
        Text(both, "error-product-new-group").ShouldBe("Pick a group or type a new one, not both.");
        both.ByTestId("purchases-new-name").GetAttribute("value").ShouldBe("Onions");
        Text(tooLong, "error-product-new-group").ShouldStartWith("Give the group a name");
        gone.ByTestId("purchases-new-form").TextContent.ShouldContain("That group isn't there any more.");
        (await MatchesAsync(home)).ShouldBeEmpty();

        async Task<IHtmlDocument> RefusedAsync(params (string, string)[] fields)
        {
            HttpResponseMessage response = await AnswerAsync(home, purchase, 1, fields);
            response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            return await response.DocumentAsync();
        }
    }

    [Test]
    public async Task AnswersThatMakeNoSenseChangeNothing()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid purchase = await home.BuyAsync(1, PickNPay, ("A", 10m), (null, 10m));

        (await AnswerAsync(home, purchase, 1)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await AnswerAsync(home, purchase, 1, ("product", "x"))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await home.Client.HtmxAsync(HttpMethod.Post, $"/purchases/items/{purchase}-1/answer/undo", [])).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await AnswerAsync(home, purchase, 1, ("product", Guid.NewGuid().ToString()))).Triggers().ShouldContain("there any more. Choose another one.");
        (await AnswerAsync(home, purchase, 2, ("answer", "not-a-product"))).Triggers().ShouldContain("This has changed since you opened it.");
        (await home.Client.HtmxAsync(HttpMethod.Post, $"/purchases/items/{purchase}-9/not-now", [])).Triggers().ShouldContain("This has changed since you opened it.");

        (await MatchesAsync(home)).ShouldBeEmpty();
    }

    [Test]
    public async Task ProductsAreFoundByNameWithTheirGroup()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid purchase = await home.BuyAsync(1, PickNPay, ("A", 10m), ("B", 10m), ("C", 10m));
        Text(await home.PageAsync($"/purchases?item={purchase}-1&as=search"), "purchases-products-message").ShouldStartWith("There are no products yet.");
        await AnswerAsync(home, purchase, 1, ("name", "Spring onions"), ("group", await GroupAsync(home, "Vegetables")));
        await AnswerAsync(home, purchase, 2, ("name", "Onions"));

        IHtmlDocument all = await home.PageAsync($"/purchases?item={purchase}-3&as=search");
        IHtmlDocument found = await home.PageAsync("/purchases/products/search?q=ONI");
        IHtmlDocument none = await home.PageAsync("/purchases/products/search?q=%25");

        Plain(all, "purchases-product").Length.ShouldBe(2);
        found.QuerySelector("nav")!.ShouldBeNull();
        found.QuerySelectorAll("[data-testid='purchases-product']").Select(product => string.Join(" / ", product.Children.Select(part => part.TextContent)))
            .ShouldBe(["Onions", "Spring onions / Vegetables"]);
        Text(none, "purchases-products-message").ShouldBe("No product has \u201c%\u201d in its name.");
    }

    [Test]
    public async Task TheThreeMostLikelyProductsShowAndMoreHasTheRest()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid purchase = await home.BuyAsync(1, Spar, ("SPAR TOMATO JAM 450G", 40m), ("HYDRO", 10m));
        ProductGroupId pantry = new(Guid.Parse(await GroupAsync(home, "Pantry")));
        await WithAsync(home, async context =>
        {
            Product jam = Product.Create("Konfyt", pantry).Value;
            context.Products.AddRange(jam, Product.Create("Bread", null).Value);
            context.Products.AddRange(Enumerable.Range(1, 12).Select(number => Product.Create($"Tomato {new string('x', number * 3)}", null).Value));
            context.Spellings.Add(Spelling.Of(SpellingKey.Of(Lib.Statements.ValueObjects.MerchantKey.Of(PickNPay), "PNP TOMATO JAM 1KG"), jam.Id));
            return await context.SaveChangesAsync(Cancellation);
        });

        IHtmlDocument page = await home.PageAsync("/purchases");
        IHtmlDocument nothingLikeIt = await home.PageAsync($"/purchases?item={purchase}-2");

        IElement more = page.ByTestId("purchases-likely-more");
        Plain(page, "purchases-likely").Length.ShouldBe(10);
        page.QuerySelectorAll("[data-testid='purchases-likely']").Take(4).Select(product => string.Join(" / ", product.Children.Select(part => part.TextContent)))
            .ShouldBe(["Konfyt / Pantry", "Tomato xxx", "Tomato xxxxxx", "Tomato xxxxxxxxx"]);
        Plain(more, "purchases-likely").Length.ShouldBe(7);
        more.HasAttribute("open").ShouldBeFalse();
        nothingLikeIt.QuerySelector("[data-testid='purchases-likely-products']").ShouldBeNull();
        nothingLikeIt.ByTestId("purchases-something-else").ShouldNotBeNull();
        await ItShouldSortTheItemAndShowNoneForTheNext();

        async Task ItShouldSortTheItemAndShowNoneForTheNext()
        {
            IHtmlDocument next = await AnsweredAsync(home, purchase, 1, ("product", page.ByTestId("purchases-likely").GetAttribute("value")!));
            Text(next, "mnl-toast").ShouldStartWith("Konfyt, 1 item");
            Text(next, "purchases-text").ShouldBe("HYDRO");
            next.QuerySelector("[data-testid='purchases-likely']").ShouldBeNull();
        }
    }

    [Test]
    public async Task AnAnswerMakesItsProductLikelyForTheNextItem()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid purchase = await home.BuyAsync(1, PickNPay, ("PNP UIE BRUIN 1KG", 20m), ("UIE BRUIN LOS", 10m));

        IHtmlDocument next = await AnsweredAsync(home, purchase, 1, ("name", "Onions"));
        IHtmlDocument undone = await UndoAsync(home, next);

        Text(next, "purchases-text").ShouldBe("UIE BRUIN LOS");
        Plain(next, "purchases-likely").ShouldBe(["Onions"]);
        Plain(undone, "purchases-likely").ShouldBeEmpty();
    }

    [Test]
    public async Task SomeoneWhoCanOnlyViewSeesTheItemsAndIsRefusedAnAnswer()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid purchase = await home.BuyAsync(1, PickNPay, ("A", 10m), ("B", 10m));
        await WithAsync(home, context =>
        {
            context.Products.Add(Product.Create("A", null).Value);
            return context.SaveChangesAsync(Cancellation);
        });
        await using PostgresTestWebApplicationFactory factory = fixture.CreateFactory(BudgetOn, role: "Menlo.Reader");
        using HttpClient reader = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        IHtmlDocument page = await (await reader.GetAsync("/purchases?as=new", Cancellation)).DocumentAsync();
        IHtmlDocument choices = await (await reader.GetAsync("/purchases", Cancellation)).DocumentAsync();

        Text(page, "purchases-text").ShouldBe("A");
        page.ByTestId("purchases-see-receipt").ShouldNotBeNull();
        page.ByTestId("purchases-next").GetAttribute("href").ShouldBe($"/purchases?item={purchase}-2");
        page.QuerySelector("[data-testid='purchases-open'] button, [data-testid='purchases-open'] form").ShouldBeNull();
        choices.QuerySelector("[data-testid='purchases-likely']").ShouldBeNull();
        foreach (string action in new[] { "answer", "answer/undo", "not-now" })
        {
            (await reader.HtmxAsync(HttpMethod.Post, $"/purchases/items/{purchase}-1/{action}", [new("answer", "not-a-product")])).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }

        (await MatchesAsync(home)).ShouldBeEmpty();
    }

    [Test]
    public async Task TheReceiptMarksTheItemAndClosesBackToIt()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid purchase = await home.BuyAsync(1, PickNPay, ("A", 10m), ("B", 10m));
        string url = (await home.PageAsync($"/purchases?item={purchase}-2")).ByTestId("purchases-see-receipt").GetAttribute("href")!;

        IHtmlDocument receipt = await home.PageAsync(url);

        url.ShouldBe($"/purchases/receipts/{purchase}?item=2#receipt-item-2");
        receipt.QuerySelectorAll("[data-testid='purchase-receipt-item-marked']").ShouldHaveSingleItem().Closest("#receipt-item-2").ShouldNotBeNull();
        receipt.ByTestId("purchase-receipt-close").GetAttribute("href").ShouldBe($"/purchases?item={purchase}-2");
        (await home.PageAsync($"/purchases/receipts/{purchase}?item=9")).FindByTestId("purchase-receipt-item-marked").ShouldBeNull();
    }

    [Test]
    public async Task HomeHasOneTaskForAllItemsAndNoneWhenEverythingIsSorted()
    {
        int year = 0;
        await using HomeHousehold july = await HomeHousehold.StartAsync(fixture);
        year = july.Year;
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        year.ShouldNotBe(home.Year);
        Guid purchase = await home.BuyAsync(1, PickNPay, ("A", 10m), ("a 2kg", 10m), ("B", 10m));

        IHtmlDocument two = await july.PageAsync("/");
        await AnswerAsync(home, purchase, 1, ("answer", "not-a-product"));
        IHtmlDocument one = await july.PageAsync("/");
        IHtmlDocument done = await AnsweredAsync(home, purchase, 3, ("answer", "not-a-product"));
        IHtmlDocument none = await july.PageAsync("/");

        two.ByTestId("mnl-task-panel-open").QuerySelector("h3")!.TextContent.ShouldBe("2 items to sort");
        two.ByTestId("mnl-task-panel-open").TextContent.ShouldContain("When you have time");
        two.ByTestId("home-task-action").GetAttribute("href").ShouldBe("/purchases");
        Text(two, "home-task-action").ShouldBe("Sort");
        one.ByTestId("mnl-task-panel-open").QuerySelector("h3")!.TextContent.ShouldBe("1 item to sort");
        Text(done, "purchases-title").ShouldBe("Everything is sorted");
        none.FindByTestId("home-task-action").ShouldBeNull();
    }

    [Test]
    public async Task ALongListShowsTheTenAroundTheOpenItem()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid purchase = await home.BuyAsync(1, PickNPay, [.. Enumerable.Range(0, 23).Select(item => ((string?)$"ITEM {(char)('A' + item)}", (decimal?)2m))]);

        IHtmlDocument page = await home.PageAsync($"/purchases?item={purchase}-12");

        Text(page, "purchases-count").ShouldBe("12 of 23");
        page.FindByTestId("purchases-marks").ShouldBeNull();
        IHtmlCollection<IElement> near = page.QuerySelectorAll("[data-testid='purchases-others'] a");
        near.Length.ShouldBe(10);
        near.Index().Single(link => link.Item.HasAttribute("aria-current")).ShouldSatisfyAllConditions(
            link => link.Index.ShouldBe(1),
            link => link.Item.TextContent.ShouldContain("ITEM L"));
    }

    [Test]
    public async Task MenloStartsWithTheGroups()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);

        string[] groups = await GroupsAsync(home);

        foreach (string group in new[]
        {
            "Vegetables", "Fruit", "Meat and fish", "Dairy and eggs", "Bakery", "Pantry", "Frozen food", "Snacks and sweets", "Drinks", "Takeaways and coffee",
            "Cleaning", "Toiletries", "Medicine", "Children", "Pets", "Garden", "Tools and repairs", "Furniture and appliances",
            "Clothes and shoes", "Car", "School and office", "Toys and gifts"
        })
        {
            groups.ShouldContain(group);
        }
    }

    [Test]
    public async Task OtherFeaturesReadWhatAnItemIs()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid purchase = await home.BuyAsync(1, PickNPay, ("A", 10m), ("TIP", 10m), ("B", 10m));
        await AnswerAsync(home, purchase, 1, ("name", "Onions"));
        await AnswerAsync(home, purchase, 2, ("answer", "not-a-product"));

        using IServiceScope scope = home.Services.CreateScope();
        IReadOnlyDictionary<int, SortedItem> answers = await scope.ServiceProvider.GetRequiredService<IPurchases>().AnswersOfAsync(new PurchaseId(purchase), Cancellation);

        answers.Count.ShouldBe(2);
        (answers[1].Answer is SortedProduct { Name: "Onions" }).ShouldBeTrue();
        (answers[2].Answer is NotAProduct).ShouldBeTrue();
    }

    private static Task<HttpResponseMessage> AnswerAsync(StatementHousehold home, Guid purchase, int position, params (string Name, string Value)[] fields) =>
        home.Client.HtmxAsync(
            HttpMethod.Post,
            $"/purchases/items/{purchase}-{position}/answer",
            [.. fields.Select(field => new KeyValuePair<string, string>(field.Name, field.Value))]);

    private static async Task<IHtmlDocument> AnsweredAsync(StatementHousehold home, Guid purchase, int position, params (string Name, string Value)[] fields)
    {
        HttpResponseMessage response = await AnswerAsync(home, purchase, position, fields);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.DocumentAsync();
    }

    private static async Task<IHtmlDocument> UndoAsync(StatementHousehold home, IHtmlDocument answered)
    {
        HttpResponseMessage response = await home.Client.HtmxAsync(HttpMethod.Post, UndoUrl(answered), [SpellingOf(answered)]);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Triggers().ShouldNotContain(MnlToastMessage.EventName);
        return await response.DocumentAsync();
    }

    private static string UndoUrl(IHtmlDocument answered) => answered.ByTestId("purchases-undo").GetAttribute("hx-post")!;

    private static KeyValuePair<string, string> SpellingOf(IHtmlDocument answered) =>
        new("spelling", answered.ByTestId("purchases-undo").GetAttribute("hx-vals")!.Split('"')[3]);

    // What the receipt page says each item is
    private static async Task<string[]> ProductsOnAsync(StatementHousehold home, Guid purchase) =>
        Plain(await home.PageAsync($"/purchases/receipts/{purchase}"), "purchase-receipt-item-product");

    private static Task<Product?> ProductAsync(StatementHousehold home, string name) =>
        WithAsync(home, context => context.Products.AsNoTracking().SingleOrDefaultAsync(product => product.Name == name, Cancellation));

    private static Task<string> GroupAsync(StatementHousehold home, string name) =>
        WithAsync(home, async context => (await context.ProductGroups.AsNoTracking().SingleAsync(group => group.Name == name, Cancellation)).Id.ToString());

    private static Task<string[]> GroupsAsync(StatementHousehold home) =>
        WithAsync(home, context => context.ProductGroups.Select(group => group.Name).ToArrayAsync(Cancellation));

    private static Task<List<ItemMatch>> MatchesAsync(StatementHousehold home) =>
        WithAsync(home, context => context.ItemMatches.AsNoTracking().ToListAsync(Cancellation));

    private static async Task<T> WithAsync<T>(StatementHousehold home, Func<IPurchaseContext, Task<T>> act)
    {
        using IServiceScope scope = home.Services.CreateScope();
        return await act(scope.ServiceProvider.GetRequiredService<IPurchaseContext>());
    }

    private static async Task EventuallyAsync(Func<Task<bool>> holds)
    {
        for (int attempt = 0; attempt < 100; attempt++)
        {
            if (await holds())
            {
                return;
            }

            await Task.Delay(50, Cancellation);
        }

        throw new TimeoutException("It didn't happen within 5 seconds.");
    }

    // Groups stay in the shared database, so each run names its own
    private static string UniqueName(string name) => $"{name} {Guid.NewGuid():N}";

    private static string Text(IHtmlDocument page, string testId) => Spaced(page.ByTestId(testId));

    private static string Spaced(IElement element) =>
        string.Join(' ', element.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string[] Plain(IParentNode page, string testId) =>
        [.. page.QuerySelectorAll($"[data-testid='{testId}']").Select(Spaced)];
}
