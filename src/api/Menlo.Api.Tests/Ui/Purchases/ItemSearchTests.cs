using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Menlo.Api.Purchases;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Purchases;
using Menlo.Api.Tests.Statements;
using Menlo.Application.Purchases;
using Menlo.Lib.Purchases.Enums;
using Menlo.Lib.Purchases.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;

namespace Menlo.Api.Tests.Ui.Purchases;

/// <summary>
/// Matching items by their spelling and their meaning, against PostgreSQL and a stand-in for the model.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel(["Receipts", "Statements"])]
public sealed class ItemSearchTests(PostgresApiFixture fixture)
{
    private const string Spar = "Spar";
    private const string PickNPay = "Pick n Pay";

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task AnItemThatBothSearchesFindIsMatchedAndTeachesNothing()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture, embedder: new(["uie bruin", "uie bruin los", "ajuin"]));
        Guid first = await home.BuyAsync(1, PickNPay, ("UIE BRUIN 1KG", 10m), ("BREAD", 10m));
        await SortAsync(home, first, 1, "Onions");
        await SortAsync(home, first, 2, "Brown bread");

        Guid later = await home.BuyAsync(2, Spar, ("SPAR UIE BRUIN LOS", 10m), ("AJUIN", 10m), ("BREAD ROLL", 10m), ("BREAD", 10m));
        await SettledAsync(home, later, ["Onions", "Not sorted", "Not sorted", "Brown bread"]);

        (await OriginsAsync(home, later)).ShouldBe([MatchOrigin.Searches, null, null, MatchOrigin.Searches]);
        (await SpellingsAsync(home)).ShouldBe(["BREAD", "UIE BRUIN"], "only a member's answer adds a spelling");
        await ItShouldSuggestByMeaning();
        await ItShouldSayWhoMatchedIt();

        async Task ItShouldSuggestByMeaning()
        {
            IHtmlDocument page = await home.PageAsync($"/purchases?item={later}-2");
            Plain(page, "purchases-likely")[0].ShouldStartWith("Onions");
        }

        async Task ItShouldSayWhoMatchedIt()
        {
            IHtmlDocument receipt = await home.PageAsync($"/purchases/receipts/{later}");
            receipt.QuerySelectorAll("[data-testid='purchase-receipt-item']")
                .Select(item => item.FindByTestId("purchase-receipt-item-by-menlo")?.TextContent)
                .ShouldBe(["Matched by Menlo", null, null, "Matched by Menlo"]);
            IHtmlDocument product = await home.PageAsync($"/purchases/products/{await ProductAsync(home, "Onions")}");
            product.QuerySelectorAll("[data-testid='product-item']")
                .Select(item => item.FindByTestId("product-item-by-menlo")?.TextContent)
                .ShouldBe(["Matched by Menlo", null]);
        }
    }

    [Test]
    public async Task WithoutAModelOnlyKnownTextsAreMatched()
    {
        StandInEmbedder off = new() { Model = null };
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture, embedder: off);
        Guid first = await home.BuyAsync(1, PickNPay, ("MILK 2L", 10m));
        await SortAsync(home, first, 1, "Milk");

        Guid later = await home.BuyAsync(2, Spar, ("MILK", 10m));
        Guid last = await home.BuyAsync(3, PickNPay, ("MILK", 10m));
        await SettledAsync(home, last, ["Milk"]);

        (await ProductsOnAsync(home, later)).ShouldBe(["Not sorted"]);
        off.Asked.ShouldBeEmpty();
        Plain(await home.PageAsync($"/purchases?item={later}-1"), "purchases-likely").ShouldBe(["Milk"]);
    }

    [Test]
    public async Task WhileTheModelIsAwaySortingWorksAndTheItemsAreMatchedLater()
    {
        StandInEmbedder model = new() { IsAway = true };
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture, embedder: model);
        Guid first = await home.BuyAsync(1, PickNPay, ("MILK 2L", 10m));
        await SortAsync(home, first, 1, "Milk");
        Guid later = await home.BuyAsync(2, Spar, ("MILK", 10m), ("MILK LONG LIFE", 10m));
        Guid known = await home.BuyAsync(3, PickNPay, ("MILK 1L", 10m));
        await SettledAsync(home, known, ["Milk"]);

        (await ProductsOnAsync(home, later)).ShouldBe(["Not sorted", "Not sorted"]);
        Plain(await home.PageAsync($"/purchases?item={later}-1"), "purchases-likely").ShouldBe(["Milk"]);

        await SortAsync(home, later, 2, "Long life milk");
        model.IsAway = false;
        home.Services.GetRequiredService<ItemMatchingSignal>().Ask();
        await SettledAsync(home, later, ["Milk", "Long life milk"]);
        (await OriginsAsync(home, later)).ShouldBe([MatchOrigin.Searches, MatchOrigin.Answer]);
    }

    [Test]
    public async Task AnAnswerWhileTheModelIsBusyStays()
    {
        StandInEmbedder model = new();
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture, embedder: model);
        Guid first = await home.BuyAsync(1, PickNPay, ("MILK 2L", 10m));
        await SortAsync(home, first, 1, "Milk");
        TaskCompletionSource busy = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource answered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await EventuallyAsync(() => Task.FromResult(model.Asked.Contains("title: none | text: milk")));
        model.Meanwhile = () =>
        {
            busy.TrySetResult();
            return answered.Task;
        };

        Guid later = await home.BuyAsync(2, Spar, ("MILK FRESH", 10m), ("MILK", 10m));
        await busy.Task.WaitAsync(TimeSpan.FromSeconds(5), Cancellation);
        await SortAsync(home, later, 2, "Goat milk");
        answered.SetResult();
        Guid last = await home.BuyAsync(3, "Checkers", ("MILK 2L", 10m), ("MILK FRESH", 10m));
        await EventuallyAsync(async () => await WithAsync(home, context => context.TextVectors.AnyAsync(vector => vector.Text.EndsWith("goat milk"), Cancellation)));

        (await ProductsOnAsync(home, later))[1].ShouldBe("Goat milk");
        (await OriginsAsync(home, later))[1].ShouldBe(MatchOrigin.Answer);
        (await ProductsOnAsync(home, last))[0].ShouldBe("Not sorted", "two products have that text now, so neither is first");
    }

    [Test]
    public async Task AnotherLimitLooksAgainAtWhatTheSearchesFoundAndAtNothingElse()
    {
        string[][] meanings = [["tomato sauce", "tomato sauce hot"]];
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture, embedder: new(meanings));
        Guid first = await home.BuyAsync(1, PickNPay, ("TOMATO SAUCE 2L", 10m), ("TOMATO SAUCE 1L", 10m), ("EGGS", 10m));
        await SortAsync(home, first, 1, "Tomato sauce");
        await SortAsync(home, first, 3, "Eggs");
        Guid known = await home.BuyAsync(2, PickNPay, ("TOMATO SAUCE 3L", 10m));
        Guid found = await home.BuyAsync(3, Spar, ("TOMATO SAUCE HOT", 10m), ("TOMATO SAUCE", 10m), ("TOMATO SAUCE HOT 2L", 10m));
        await SettledAsync(home, known, ["Tomato sauce"]);
        await SettledAsync(home, found, ["Tomato sauce", "Tomato sauce", "Tomato sauce"]);
        string eggs = (await ProductAsync(home, "Eggs")).ToString();
        await home.Client.HtmxAsync(HttpMethod.Post, $"/purchases/items/{found}-3/move", [new("product", eggs)]);

        StandInEmbedder other = new(meanings) { Model = "another" };
        await using PostgresTestWebApplicationFactory restarted = StatementHosts.Create(fixture, keepStatements: true, matchItems: true, embedder: other, minSpellingScore: 0.9);
        _ = restarted.CreateClient();

        await SettledAsync(home, found, ["Not sorted", "Tomato sauce", "Eggs"]);
        (await OriginsAsync(home, found)).ShouldBe([null, MatchOrigin.Searches, MatchOrigin.ByHand]);
        (await OriginsAsync(home, first)).ShouldBe([MatchOrigin.Answer, MatchOrigin.Answer, MatchOrigin.Answer]);
        (await OriginsAsync(home, known)).ShouldBe([MatchOrigin.KnownSpelling]);
        (await WithAsync(home, context => context.TextVectors.Select(vector => vector.Model).Distinct().ToArrayAsync(Cancellation))).ShouldBe(["another"]);
        (await WithAsync(home, context => context.MatchingRuns.AsNoTracking().SingleAsync(Cancellation))).MinSpellingScore.ShouldBe(0.9);
    }

    [Test]
    public async Task AWrongMatchIsCorrectedForEveryItemWithThatText()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture, embedder: new(["tom prsv", "tom prsv jam"]));
        Guid first = await home.BuyAsync(1, PickNPay, ("TOM PRSV", 10m), ("EGGS", 10m));
        await SortAsync(home, first, 1, "Tomato preserve");
        await SortAsync(home, first, 2, "Tomato jam");
        Guid wrong = await home.BuyAsync(2, Spar, ("SPAR TOM PRSV JAM 450G", 10m), ("SPAR TOM PRSV JAM", 10m), ("SPAR TOM PRSV JAM", 10m));
        await SettledAsync(home, wrong, ["Tomato preserve", "Tomato preserve", "Tomato preserve"]);
        string jam = (await ProductAsync(home, "Tomato jam")).ToString();
        string receipt = $"https://localhost/purchases/receipts/{wrong}?item=1";

        IHtmlDocument page = await home.PageAsync($"/purchases/receipts/{wrong}");
        string move = page.ByTestId("purchase-receipt-item-move").GetAttribute("hx-get")!;
        IHtmlDocument panel = await (await home.Client.HtmxAsync(HttpMethod.Get, move)).DocumentAsync();
        IHtmlDocument other = await (await home.Client.HtmxAsync(HttpMethod.Get, $"/purchases/items/{first}-1/move")).DocumentAsync();
        await MoveAsync(home, $"/purchases/items/{wrong}-3/move", receipt, ("answer", "not-a-product"));
        HttpResponseMessage moved = await MoveAsync(home, move, receipt, ("product", jam), ("for-every", "true"));

        panel.QuerySelector("label:has(#for-every)")!.TextContent.Trim().ShouldBe("Use this for every SPAR TOM PRSV JAM at Spar");
        panel.QuerySelector("#for-every")!.GetAttribute("form").ShouldBe("correction-products");
        panel.ByTestId("correction-not-a-product").GetAttribute("hx-include").ShouldBe("#for-every");
        other.QuerySelector("#for-every").ShouldBeNull("it follows a spelling, which can be moved itself");
        moved.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        moved.Headers.GetValues("HX-Location").Single().ShouldContain($"/purchases/receipts/{wrong}?item=1");
        (await ProductsOnAsync(home, wrong)).ShouldBe(["Tomato jam", "Tomato jam", "Not a product"]);
        (await OriginsAsync(home, wrong)).ShouldBe([MatchOrigin.Answer, MatchOrigin.Answer, MatchOrigin.ByHand]);
        (await SpellingsAsync(home)).ShouldBe(["EGGS", "SPAR TOM PRSV JAM", "TOM PRSV"]);
    }

    [Test]
    public async Task UndoOfANewProductAlsoTakesBackWhatTheSearchesMadeOfIt()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture, embedder: new());
        Guid purchase = await home.BuyAsync(1, PickNPay, ("MILK 2L", 10m));
        Guid other = await home.BuyAsync(2, Spar, ("MILK", 10m));
        IHtmlDocument answered = await SortAsync(home, purchase, 1, "Mlik");
        await SettledAsync(home, other, ["Mlik"]);

        await home.Client.HtmxAsync(
            HttpMethod.Post,
            answered.ByTestId("purchases-undo").GetAttribute("hx-post")!,
            [new("spelling", answered.ByTestId("purchases-undo").GetAttribute("hx-vals")!.Split('"')[3])]);

        (await ProductsOnAsync(home, purchase)).ShouldBe(["Not sorted"]);
        (await ProductsOnAsync(home, other)).ShouldBe(["Not sorted"]);
        (await WithAsync(home, context => context.Products.CountAsync(Cancellation))).ShouldBe(0);
    }

    private static async Task<HttpResponseMessage> MoveAsync(StatementHousehold home, string url, string from, params (string Name, string Value)[] fields)
    {
        HttpRequestMessage request = new(HttpMethod.Post, url)
        {
            Content = new FormUrlEncodedContent(fields.Select(field => KeyValuePair.Create(field.Name, field.Value)))
        };
        request.Headers.Add("HX-Request", "true");
        request.Headers.Add("HX-Current-URL", from);
        return await home.Client.SendAsync(request, Cancellation);
    }

    private static async Task<IHtmlDocument> SortAsync(StatementHousehold home, Guid purchase, int position, string name)
    {
        HttpResponseMessage response = await home.Client.HtmxAsync(HttpMethod.Post, $"/purchases/items/{purchase}-{position}/answer", [new("name", name)]);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.DocumentAsync();
    }

    private static async Task SettledAsync(StatementHousehold home, Guid purchase, string[] products)
    {
        string[] seen = [];
        try
        {
            await EventuallyAsync(async () => (seen = await ProductsOnAsync(home, purchase)).SequenceEqual(products));
        }
        catch (TimeoutException)
        {
            seen.ShouldBe(products);
        }
    }

    private static async Task<string[]> ProductsOnAsync(StatementHousehold home, Guid purchase) =>
        Plain(await home.PageAsync($"/purchases/receipts/{purchase}"), "purchase-receipt-item-product");

    private static async Task<MatchOrigin?[]> OriginsAsync(StatementHousehold home, Guid purchase)
    {
        using IServiceScope scope = home.Services.CreateScope();
        PurchaseDto found = (await scope.ServiceProvider.GetRequiredService<PurchaseHandlers>().GetAsync(purchase, Cancellation))!;
        return [.. found.Items.Select(item => item.MatchOrigin)];
    }

    private static Task<string[]> SpellingsAsync(StatementHousehold home) => WithAsync(home, async context =>
        (await context.Spellings.AsNoTracking().ToListAsync(Cancellation)).Select(spelling => spelling.Text.Value).Order(StringComparer.Ordinal).ToArray());

    private static Task<ProductId> ProductAsync(StatementHousehold home, string name) =>
        WithAsync(home, async context => (await context.Products.AsNoTracking().SingleAsync(product => product.Name == name, Cancellation)).Id);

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

    private static string[] Plain(IParentNode page, string testId) =>
    [
        .. page.QuerySelectorAll($"[data-testid='{testId}']")
            .Select(element => string.Join(' ', element.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))
    ];
}
