using Menlo.Api.Budget;
using Menlo.Api.Purchases;
using Menlo.Api.Receipts;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Purchases;
using Menlo.Api.Tests.Statements;
using Menlo.Application.Purchases;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Purchases;
using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.Enums;
using Menlo.Lib.Purchases.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;

namespace Menlo.Api.Tests.Receipts;

/// <summary>
/// Saving a receipt whose items have an answer already, against PostgreSQL.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel(["Receipts", "Statements"])]
public sealed class ReceiptAnswerTests(PostgresApiFixture fixture)
{
    private const string PickNPay = "Pick n Pay";

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task ANewProductInANewGroupIsMadeAndSortsOlderItemsWithTheText()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid older = await home.BuyAsync(1, PickNPay, ("BRAAI WOOD 5KG", 40m), ("MILK", 10m));
        string group = NewGroup();

        Guid purchase = await SaveAsync(home, ("Braai Wood 10kg", New("Braai wood", group)), ("BRAAI WOOD 1KG", null), ("BREAD", null));

        (await AnswersAsync(home, older)).ShouldBe(["Braai wood", null]);
        (await AnswersAsync(home, purchase)).ShouldBe(["Braai wood", "Braai wood", null]);
        (await WithAsync(home, context => context.ItemMatches.AsNoTracking().ToListAsync(Cancellation))).ShouldAllBe(match => match.Origin == MatchOrigin.Answer);
        (Product product, Spelling spelling) = await WithAsync(home, async context => (
            await context.Products.AsNoTracking().SingleAsync(Cancellation), await context.Spellings.AsNoTracking().SingleAsync(Cancellation)));
        (spelling.Text.Value, spelling.ProductId, spelling.AddedProduct, spelling.AddedGroup).ShouldBe(("BRAAI WOOD", product.Id, true, true));
        product.GroupId.ShouldBe((await GroupsAsync(home, group)).ShouldHaveSingleItem().Id);
    }

    [Test]
    public async Task TheSameNewProductAndGroupAreMadeOnce()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        string group = NewGroup();

        Guid purchase = await SaveAsync(
            home, ("WOOD", New("Braai wood", group)), ("LOGS", New("braai WOOD", group)), ("CHARCOAL", New("Charcoal", group.ToUpperInvariant())));

        (await AnswersAsync(home, purchase)).ShouldBe(["Braai wood", "Braai wood", "Charcoal"]);
        ProductGroup made = (await GroupsAsync(home, group)).ShouldHaveSingleItem();
        (await WithAsync(home, context => context.Products.AsNoTracking().ToListAsync(Cancellation))).Select(product => product.GroupId).ShouldBe([made.Id, made.Id]);
    }

    [Test]
    public async Task OfTwoAnswersForOneTextTheFirstIsRememberedAndTheSecondIsSetByHand()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);

        Guid purchase = await SaveAsync(home, ("SPECIAL", New("Onions")), ("SPECIAL", New("Carrots")), ("SPECIAL", new(NotAProduct: true)), ("SPECIAL", null));

        (await AnswersAsync(home, purchase)).ShouldBe(["Onions", "Carrots", "Not a product", "Onions"]);
        (await OriginsAsync(home, purchase)).ShouldBe([MatchOrigin.Answer, MatchOrigin.ByHand, MatchOrigin.ByHand, MatchOrigin.Answer]);
        (await WithAsync(home, context => context.Spellings.AsNoTracking().CountAsync(Cancellation))).ShouldBe(1);
    }

    [Test]
    public async Task AnotherProductForAKnownTextCountsForThatItemOnly()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        Guid first = await SaveAsync(home, ("UIE BRUIN", New("Onions")));
        Guid onions = await WithAsync(home, context => context.Products.Select(product => product.Id.Value).SingleAsync(Cancellation));

        Guid second = await SaveAsync(home, ("UIE BRUIN", New("Carrots")), ("Uie Bruin 1kg", new(ProductId: onions)), ("UIE BRUIN", null));

        (await AnswersAsync(home, first)).ShouldBe(["Onions"]);
        (await AnswersAsync(home, second)).ShouldBe(["Carrots", "Onions", null]);
        (await OriginsAsync(home, second)).ShouldBe([MatchOrigin.ByHand, MatchOrigin.KnownSpelling]);
        (await WithAsync(home, context => context.Spellings.AsNoTracking().SingleAsync(Cancellation))).ProductId.ShouldBe(new ProductId(onions));
    }

    [Test]
    public async Task TwoReceiptsWithTheSameNewProductSavedAtTheSameTimeMakeItOnce()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        for (int round = 1; round <= 5; round++)
        {
            string name = $"Wood {round}";
            string text = $"WOOD {(char)('A' + round)}";

            Guid[] purchases = await Task.WhenAll(SaveAsync(home, (text, New(name))), SaveAsync(home, (text, New(name))));

            foreach (Guid purchase in purchases)
            {
                (await AnswersAsync(home, purchase)).ShouldBe([name]);
            }
        }

        (await WithAsync(home, context => context.Products.CountAsync(Cancellation))).ShouldBe(5);
        (await WithAsync(home, context => context.Spellings.CountAsync(Cancellation))).ShouldBe(5);
    }

    [Test]
    public async Task AnItemWithoutATextIsSetByHand()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);

        Guid purchase = await SaveAsync(home, (null, New("Onions")));

        (await AnswersAsync(home, purchase)).ShouldBe(["Onions"]);
        (await OriginsAsync(home, purchase)).ShouldBe([MatchOrigin.ByHand]);
    }

    [Test]
    public async Task ARefusedPaymentOrADiscardedReceiptMakesNothing()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        string group = NewGroup();
        (Guid receipt, SaveReceiptRequest request) = await ReceiptAsync(home, ("WOOD", New("Braai wood", group)));

        HttpResponseMessage refused = await PostAsync(home, receipt, request with { Splits = [new(home.Groceries, null, 20m)] });
        await home.Client.DeleteAsync($"/api/budgets/{home.Year}/receipts/{receipt}", Cancellation);

        refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        await ItShouldHaveMadeNothingAsync(home, group);
    }

    [Test]
    public async Task AnAnswerThatCantBeUsedIsRefusedAndTheReceiptStays()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        string group = NewGroup();
        ReceiptItemAnswerRequest[] wrong =
        [
            new(), new(ProductId: Guid.NewGuid()), new(ProductId: Guid.NewGuid(), NotAProduct: true), New(" "),
            new(Name: "Wood", GroupId: Guid.NewGuid()), new(Name: "Wood", GroupId: Guid.NewGuid(), NewGroup: group), new(NotAProduct: true, NewGroup: group)
        ];
        (Guid receipt, SaveReceiptRequest request) = await ReceiptAsync(home, ("COAL", New("Charcoal", group)), ("WOOD", null));

        foreach (ReceiptItemAnswerRequest answer in wrong)
        {
            HttpResponseMessage response = await PostAsync(home, receipt, request with { Items = [request.Items![0], request.Items[1] with { Answer = answer }] });
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, answer.ToString());
        }

        await ItShouldHaveMadeNothingAsync(home, group);
    }

    [Test]
    public async Task AMemberWhoCanOnlyLookCantSendAnAnswer()
    {
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture);
        (Guid receipt, SaveReceiptRequest request) = await ReceiptAsync(home, ("WOOD", New("Braai wood")));
        await using PostgresTestWebApplicationFactory readers = fixture.CreateFactory(new Dictionary<string, string?> { ["Features:Budget"] = "true" }, role: "Menlo.Reader");
        HttpClient reader = await readers.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);

        HttpResponseMessage response = await reader.PostAsJsonAsync($"/api/budgets/{home.Year}/receipts/{receipt}/payment", request, Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    private static async Task ItShouldHaveMadeNothingAsync(StatementHousehold home, string group)
    {
        (await GroupsAsync(home, group)).ShouldBeEmpty();
        (await WithAsync(home, context => context.Products.CountAsync(Cancellation))).ShouldBe(0);
        (await WithAsync(home, context => context.Spellings.CountAsync(Cancellation))).ShouldBe(0);
    }

    private static ReceiptItemAnswerRequest New(string name, string? group = null) => new(Name: name, NewGroup: group);

    // Groups stay between tests
    private static string NewGroup() => $"Group {Guid.NewGuid():N}";

    private static async Task<(Guid Receipt, SaveReceiptRequest Request)> ReceiptAsync(StatementHousehold home, params (string? Text, ReceiptItemAnswerRequest? Answer)[] items)
    {
        Guid receipt = await ReadReceipts.AddAsync(
            home.Services, home.Year, home.Member, ReadReceipts.Reading(home.Year, 50m, [.. items.Select(item => (item.Text, (decimal?)10m, (Guid?)home.Groceries))]));

        return (receipt, new SaveReceiptRequest(
            PaymentKind.ExpensePayment,
            new DateOnly(home.Year, 3, 14),
            50m,
            home.Member,
            null,
            [new(home.Groceries, null, 50m)],
            SaveAnyway: true,
            [.. items.Select((item, index) => new ReceiptItemRequest(item.Text, 10m, null, index + 1, item.Answer))]));
    }

    private static Task<HttpResponseMessage> PostAsync(StatementHousehold home, Guid receipt, SaveReceiptRequest request) =>
        home.Client.PostAsJsonAsync($"/api/budgets/{home.Year}/receipts/{receipt}/payment", request, Cancellation);

    // Saves a receipt and gives its purchase
    private static async Task<Guid> SaveAsync(StatementHousehold home, params (string? Text, ReceiptItemAnswerRequest? Answer)[] items)
    {
        (Guid receipt, SaveReceiptRequest request) = await ReceiptAsync(home, items);
        HttpResponseMessage response = await PostAsync(home, receipt, request);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Cancellation));
        PaymentDto payment = (await response.Content.ReadFromJsonAsync<PaymentDto>(Cancellation))!;

        return (await home.Client.GetFromJsonAsync<PurchaseDto>($"/api/budgets/{home.Year}/payments/{payment.Id}/purchase", Cancellation))!.Id;
    }

    // What each item is, or null when it is unsorted
    private static async Task<string?[]> AnswersAsync(StatementHousehold home, Guid purchase)
    {
        using IServiceScope scope = home.Services.CreateScope();
        IReadOnlyDictionary<int, ItemAnswer> answers = await scope.ServiceProvider.GetRequiredService<IPurchases>().AnswersOfAsync(new PurchaseId(purchase), Cancellation);
        PurchaseDto items = (await scope.ServiceProvider.GetRequiredService<PurchaseHandlers>().GetAsync(purchase, Cancellation))!;

        return [.. items.Items.Select(item => answers.TryGetValue(item.Position, out ItemAnswer answer) ? answer.Name : null)];
    }

    private static Task<MatchOrigin[]> OriginsAsync(StatementHousehold home, Guid purchase) => WithAsync(home, context => context.ItemMatches
        .Where(match => match.PurchaseId == new PurchaseId(purchase))
        .OrderBy(match => match.Position)
        .Select(match => match.Origin)
        .ToArrayAsync(Cancellation));

    private static Task<List<ProductGroup>> GroupsAsync(StatementHousehold home, string name) => WithAsync(home, context => context.ProductGroups
        .AsNoTracking()
        .Where(group => group.Name.ToLower() == name.ToLower())
        .ToListAsync(Cancellation));

    private static async Task<T> WithAsync<T>(StatementHousehold home, Func<IPurchaseContext, Task<T>> act)
    {
        using IServiceScope scope = home.Services.CreateScope();
        return await act(scope.ServiceProvider.GetRequiredService<IPurchaseContext>());
    }
}
