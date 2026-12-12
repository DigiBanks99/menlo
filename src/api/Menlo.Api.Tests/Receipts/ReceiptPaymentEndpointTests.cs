using Menlo.Api.Budget;
using Menlo.Api.Receipts;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Integration.Users;
using Menlo.Application.Budget;
using Menlo.Application.Receipts;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Receipts.Entities;
using Menlo.Lib.Receipts.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Menlo.Api.Tests.Receipts;

/// <summary>
/// Checking a receipt and saving it as a payment, against PostgreSQL. Reading is left out: each receipt is put where the
/// worker would have left it.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel("Receipts")]
public sealed class ReceiptPaymentEndpointTests(PostgresApiFixture fixture)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    private sealed record Shop(int Year, Guid Groceries, Guid Water, Guid Utilities, Guid Member, PostgresTestWebApplicationFactory Factory, HttpClient Client) : IAsyncDisposable
    {
        public string Receipts => $"/api/budgets/{Year}/receipts";

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await Factory.DisposeAsync();
        }
    }

    [Test]
    public async Task AReceiptThatWasReadIsCheckedIntoAFilledInPayment()
    {
        await using Shop shop = await StartAsync();
        Guid id = await AddReceiptAsync(shop, Reading(shop, 420m, Split(shop.Groceries, 395m), date: new DateOnly(shop.Year, 3, 14)), takenAt: Taken(shop, 3, 15));

        HttpResponseMessage response = await shop.Client.GetAsync($"{shop.Receipts}/{id}/check", Cancellation);
        ReceiptCheckDto? check = await response.Content.ReadFromJsonAsync<ReceiptCheckDto>(Json, Cancellation);

        ItShouldBeOk();
        ItShouldFillInThePayment();
        ItShouldPutTheDifferenceOnAnUnsortedSplit();
        ItShouldMarkNothingAsCouldntRead();
        ItShouldSayTheItemsDontAddUp();

        void ItShouldBeOk() => response.StatusCode.ShouldBe(HttpStatusCode.OK);

        void ItShouldFillInThePayment() => check.ShouldNotBeNull().Payment.ShouldSatisfyAllConditions(
            p => p.Kind.ShouldBe(PaymentKind.ExpensePayment),
            p => p.Date.ShouldBe(new DateOnly(shop.Year, 3, 14)),
            p => p.Amount.ShouldBe(420m),
            p => p.MemberId.ShouldBe(shop.Member),
            p => p.Note.ShouldBe("Pick n Pay"));

        void ItShouldPutTheDifferenceOnAnUnsortedSplit() => check!.Payment.Splits
            .Select(s => (s.LineId, s.CategoryId, s.Amount)).ShouldBe([((Guid?)shop.Groceries, (Guid?)null, 395m), (null, null, 25m)]);

        void ItShouldMarkNothingAsCouldntRead() => check!.CouldntRead.ShouldBeEmpty();

        void ItShouldSayTheItemsDontAddUp() =>
            check!.Messages.ShouldBe(["The items add up to R395, the slip says R420", "R25 not sorted"]);
    }

    [Test]
    public async Task ARefundIsCheckedAsARefund()
    {
        await using Shop shop = await StartAsync();
        Guid id = await AddReceiptAsync(shop, Reading(shop, 50m, Split(shop.Groceries, 50m)) with { IsRefund = true });

        ReceiptCheckDto check = (await shop.Client.GetFromJsonAsync<ReceiptCheckDto>($"{shop.Receipts}/{id}/check", Json, Cancellation))!;

        check.Payment.Kind.ShouldBe(PaymentKind.Refund);
    }

    [Test]
    public async Task AReceiptThatCouldntBeReadIsCheckedIntoAnEmptyFormWithEverythingMarked()
    {
        await using Shop shop = await StartAsync();
        Guid id = await AddReceiptAsync(shop, ReceiptReading.Empty);

        HttpResponseMessage response = await shop.Client.GetAsync($"{shop.Receipts}/{id}/check", Cancellation);
        ReceiptCheckDto? check = await response.Content.ReadFromJsonAsync<ReceiptCheckDto>(Json, Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        check.ShouldNotBeNull().ShouldSatisfyAllConditions(
            c => c.CouldntRead.ShouldBe(["amount", "date", "note"]),
            c => c.Messages.ShouldBeEmpty(),
            c => c.Payment.Amount.ShouldBeNull(),
            c => c.Payment.Date.ShouldBeNull(),
            c => c.Payment.Note.ShouldBeNull(),
            c => c.Payment.Splits.ShouldBeEmpty(),
            c => c.Payment.MemberId.ShouldBe(shop.Member));
    }

    [Test]
    public async Task AReceiptThatIsntThereIsNotChecked()
    {
        await using Shop shop = await StartAsync();
        Guid id = await AddReceiptAsync(shop, Reading(shop, 50m, Split(shop.Groceries, 50m)));
        RecordPaymentRequest payment = new(PaymentKind.ExpensePayment, new DateOnly(shop.Year, 3, 1), 50m, null, null, [new(shop.Groceries, null, 50m)]);

        HttpStatusCode[] answers =
        [
            (await shop.Client.GetAsync($"{shop.Receipts}/{Guid.NewGuid()}/check", Cancellation)).StatusCode,
            (await shop.Client.GetAsync($"/api/budgets/{shop.Year + 1}/receipts/{id}/check", Cancellation)).StatusCode,
            (await shop.Client.PostAsJsonAsync($"{shop.Receipts}/{Guid.NewGuid()}/payment", payment, Cancellation)).StatusCode,
            (await shop.Client.PostAsJsonAsync($"/api/budgets/{shop.Year + 1}/receipts/{id}/payment", payment, Cancellation)).StatusCode
        ];

        answers.ShouldAllBe(status => status == HttpStatusCode.NotFound);
        (await ReceiptsStoredAsync(id)).ShouldBe(1);
    }

    [Test]
    [Arguments("Waiting")]
    [Arguments("Reading")]
    public async Task AReceiptNotYetReadIsNeitherCheckedNorSaved(string status)
    {
        await using Shop shop = await StartAsync();
        Guid id = await AddReceiptAsync(shop, Reading(shop, 50m, Split(shop.Groceries, 50m)));
        await ReceiptHosts.SetStatusAsync(fixture, id, status, Cancellation);
        RecordPaymentRequest payment = new(PaymentKind.ExpensePayment, new DateOnly(shop.Year, 3, 1), 50m, null, null, [new(shop.Groceries, null, 50m)]);

        HttpResponseMessage check = await shop.Client.GetAsync($"{shop.Receipts}/{id}/check", Cancellation);
        HttpResponseMessage save = await shop.Client.PostAsJsonAsync($"{shop.Receipts}/{id}/payment", payment, Cancellation);

        ItShouldBeAConflict();
        ItShouldKeepTheReceipt();

        void ItShouldBeAConflict()
        {
            check.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            save.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        }

        void ItShouldKeepTheReceipt() => ReceiptsStoredAsync(id).Result.ShouldBe(1);
    }

    [Test]
    public async Task ACheckedReceiptIsSavedAsAPaymentAndTheReceiptAndItsPhotosAreDeleted()
    {
        await using Shop shop = await StartAsync();
        Guid id = await AddReceiptAsync(shop, Reading(shop, 80m, Split(shop.Groceries, 50m), Split(shop.Water, 30m)), photos: 2);
        ReceiptCheckDto check = (await shop.Client.GetFromJsonAsync<ReceiptCheckDto>($"{shop.Receipts}/{id}/check", Json, Cancellation))!;
        RecordPaymentRequest request = ToRequest(check);

        HttpResponseMessage response = await shop.Client.PostAsJsonAsync($"{shop.Receipts}/{id}/payment", request, Cancellation);
        PaymentDto? payment = await response.Content.ReadFromJsonAsync<PaymentDto>(Json, Cancellation);
        HttpResponseMessage receipt = await shop.Client.GetAsync($"{shop.Receipts}/{id}", Cancellation);
        HttpResponseMessage photo = await shop.Client.GetAsync($"{shop.Receipts}/{id}/photos/1", Cancellation);
        List<MonthPaymentDto> onTheLine = (await shop.Client.GetFromJsonAsync<List<MonthPaymentDto>>(
            $"/api/budgets/{shop.Year}/lines/{shop.Groceries}/months/3/payments", Json, Cancellation))!;

        ItShouldBeCreated();
        ItShouldPointToThePayment();
        ItShouldRecordWhatWasChecked();
        ItShouldDeleteTheReceiptAndItsPhotos();

        void ItShouldBeCreated() => response.StatusCode.ShouldBe(HttpStatusCode.Created);

        void ItShouldPointToThePayment() => response.Headers.Location
            .ShouldBe(new Uri($"/api/budgets/{shop.Year}/payments/{payment!.Id}", UriKind.Relative));

        void ItShouldRecordWhatWasChecked()
        {
            onTheLine.Select(p => (p.PaymentId, p.SplitAmount)).ShouldBe([(payment!.Id, 50m)]);
            payment.ShouldSatisfyAllConditions(
                p => p.Kind.ShouldBe(PaymentKind.ExpensePayment),
                p => p.Amount.ShouldBe(80m),
                p => p.Note.ShouldBe("Pick n Pay"),
                p => p.MemberId.ShouldBe(shop.Member),
                p => p.Splits.Select(s => (s.LineId, s.Amount)).ShouldBe([(shop.Groceries, 50m), (shop.Water, 30m)], ignoreOrder: true));
        }

        void ItShouldDeleteTheReceiptAndItsPhotos()
        {
            receipt.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            photo.StatusCode.ShouldBe(HttpStatusCode.NotFound);
            ReceiptsStoredAsync(id).Result.ShouldBe(0);
            PhotosStoredAsync(id).Result.ShouldBe(0);
        }
    }

    [Test]
    public async Task APaymentThatBreaksARuleIsRefusedAndTheReceiptStays()
    {
        await using Shop shop = await StartAsync();
        Guid id = await AddReceiptAsync(shop, Reading(shop, 80m, Split(shop.Groceries, 50m)));
        ReceiptCheckDto check = (await shop.Client.GetFromJsonAsync<ReceiptCheckDto>($"{shop.Receipts}/{id}/check", Json, Cancellation))!;
        // The unsorted difference names neither a line nor a category, so a member has to place it
        RecordPaymentRequest unplaced = ToRequest(check);

        HttpResponseMessage response = await shop.Client.PostAsJsonAsync($"{shop.Receipts}/{id}/payment", unplaced, Cancellation);
        HttpResponseMessage noDate = await shop.Client.PostAsJsonAsync(
            $"{shop.Receipts}/{id}/payment",
            unplaced with { Splits = [new(shop.Groceries, null, 80m)], Date = default },
            Cancellation);

        ItShouldBeRefused();
        ItShouldKeepTheReceipt();
        ItShouldNotRecordAPayment();

        void ItShouldBeRefused()
        {
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            noDate.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        void ItShouldKeepTheReceipt() => ReceiptsStoredAsync(id).Result.ShouldBe(1);

        void ItShouldNotRecordAPayment() => PaymentsStoredAsync(shop).Result.ShouldBe(0);
    }

    [Test]
    public async Task APossibleDuplicateIsWarnedAndTheReceiptStaysUnlessSaveAnywayIsSet()
    {
        await using Shop shop = await StartAsync();
        RecordPaymentRequest typed = new(
            PaymentKind.ExpensePayment, new DateOnly(shop.Year, 3, 14), 80m, null, "Pick n Pay", [new(shop.Groceries, null, 80m)]);
        (await shop.Client.PostAsJsonAsync($"/api/budgets/{shop.Year}/payments", typed, Cancellation)).EnsureSuccessStatusCode();
        Guid id = await AddReceiptAsync(shop, Reading(shop, 80m, Split(shop.Groceries, 80m), date: new DateOnly(shop.Year, 3, 14)));

        HttpResponseMessage warned = await shop.Client.PostAsJsonAsync($"{shop.Receipts}/{id}/payment", typed, Cancellation);
        using JsonDocument problem = JsonDocument.Parse(await warned.Content.ReadAsStringAsync(Cancellation));
        int afterWarning = await PaymentsStoredAsync(shop);
        int receiptAfterWarning = await ReceiptsStoredAsync(id);
        HttpResponseMessage anyway = await shop.Client.PostAsJsonAsync($"{shop.Receipts}/{id}/payment", typed with { SaveAnyway = true }, Cancellation);

        ItShouldWarnWithTheMatchingPayment();
        ItShouldKeepEverythingOnTheWarning();
        ItShouldSaveAnywayAndDeleteTheReceipt();

        void ItShouldWarnWithTheMatchingPayment()
        {
            warned.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            problem.RootElement.GetProperty("match").GetProperty("amount").GetDecimal().ShouldBe(80m);
        }

        void ItShouldKeepEverythingOnTheWarning() => (afterWarning, receiptAfterWarning).ShouldBe((1, 1));

        void ItShouldSaveAnywayAndDeleteTheReceipt()
        {
            anyway.StatusCode.ShouldBe(HttpStatusCode.Created);
            PaymentsStoredAsync(shop).Result.ShouldBe(2);
            ReceiptsStoredAsync(id).Result.ShouldBe(0);
        }
    }

    [Test]
    public async Task TheNoteIsNotMatchedToALineWhenAReceiptIsSaved()
    {
        await using Shop shop = await StartAsync();
        RecordPaymentRequest earlier = new(
            PaymentKind.ExpensePayment, new DateOnly(shop.Year, 2, 1), 10m, null, "Pick n Pay", [new(shop.Groceries, null, 10m)]);
        (await shop.Client.PostAsJsonAsync($"/api/budgets/{shop.Year}/payments", earlier, Cancellation)).EnsureSuccessStatusCode();
        Guid id = await AddReceiptAsync(shop, Reading(shop, 40m, Split(shop.Water, 40m)));
        RecordPaymentRequest request = ToRequest((await shop.Client.GetFromJsonAsync<ReceiptCheckDto>($"{shop.Receipts}/{id}/check", Json, Cancellation))!);

        HttpResponseMessage response = await shop.Client.PostAsJsonAsync($"{shop.Receipts}/{id}/payment", request, Cancellation);
        PaymentDto? payment = await response.Content.ReadFromJsonAsync<PaymentDto>(Json, Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        payment.ShouldNotBeNull().Splits.ShouldHaveSingleItem().LineId.ShouldBe(shop.Water);
    }

    [Test]
    public async Task TheBudgetIsSwitchedOff()
    {
        await using PostgresTestWebApplicationFactory factory = ReceiptHosts.Create(fixture, budgetEnabled: false);
        using HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        Guid id = Guid.NewGuid();
        RecordPaymentRequest payment = new(PaymentKind.ExpensePayment, new DateOnly(2026, 3, 1), 50m, null, null, [new(Guid.NewGuid(), null, 50m)]);

        HttpStatusCode[] answers =
        [
            (await client.GetAsync($"/api/budgets/2026/receipts/{id}/check", Cancellation)).StatusCode,
            (await client.PostAsJsonAsync($"/api/budgets/2026/receipts/{id}/payment", payment, Cancellation)).StatusCode
        ];

        answers.ShouldAllBe(status => status == HttpStatusCode.NotFound);
    }

    private static RecordPaymentRequest ToRequest(ReceiptCheckDto check) => new(
        check.Payment.Kind,
        check.Payment.Date ?? throw new InvalidOperationException("No date was read"),
        check.Payment.Amount ?? throw new InvalidOperationException("No total was read"),
        check.Payment.MemberId,
        check.Payment.Note,
        [.. check.Payment.Splits.Select(s => new PaymentSplitRequest(s.LineId, s.CategoryId, s.Amount))]);

    private static DateTimeOffset Taken(Shop shop, int month, int day) => new(shop.Year, month, day, 8, 0, 0, TimeSpan.Zero);

    private static ProposedSplit Split(Guid line, decimal amount) =>
        new(new LineId(line), null, Zar(amount), [new ReceiptLine("Items", Zar(amount))]);

    private static Money Zar(decimal amount) => Money.Create(amount, "ZAR").Value;

    private static ReceiptReading Reading(Shop shop, decimal total, params ProposedSplit[] splits) =>
        new ReceiptReading(
            Zar(total),
            new DateOnly(shop.Year, 3, 14),
            "Pick n Pay",
            false,
            [.. splits.SelectMany(s => s.Items)],
            null,
            false)
        {
            Splits = splits
        };

    private static ReceiptReading Reading(Shop shop, decimal total, ProposedSplit split, DateOnly date) =>
        Reading(shop, total, split) with { Date = date };

    private async Task<Guid> AddReceiptAsync(Shop shop, ReceiptReading reading, int photos = 1, DateTimeOffset? takenAt = null)
    {
        using IServiceScope scope = shop.Factory.Services.CreateScope();
        IReceiptContext context = scope.ServiceProvider.GetRequiredService<IReceiptContext>();
        Receipt receipt = Receipt.Send(
            shop.Year,
            new UserId(shop.Member),
            takenAt ?? Taken(shop, 3, 14),
            [.. Enumerable.Range(1, photos).Select(n => new[] { (byte)n })],
            null).Value;
        receipt.StartReading();
        receipt.Read(reading);
        context.Receipts.Add(receipt);
        await context.SaveChangesAsync(Cancellation);
        return receipt.Id.Value;
    }

    private async Task<Shop> StartAsync()
    {
        int year = TestYears.Next();
        PostgresTestWebApplicationFactory factory = ReceiptHosts.Create(fixture);
        HttpClient client = await factory.CreateAntiforgeryClientAsync(cancellationToken: Cancellation);
        (await client.PostAsJsonAsync("/api/budgets", new CreateBudgetRequest(year), Cancellation)).EnsureSuccessStatusCode();
        CategoryDto home = await AddCategoryAsync(client, year, new AddCategoryRequest("Home"));
        CategoryDto food = await AddCategoryAsync(client, year, new AddCategoryRequest("Food", home.Id));
        CategoryDto utilities = await AddCategoryAsync(client, year, new AddCategoryRequest("Utilities", home.Id));
        User payer = await UserApiTestData.ProvisionUserAsync(
            factory.Services, $"external-{Guid.NewGuid():N}", $"member-{Guid.NewGuid():N}@menlo.app", "Receipt Test Member");
        Guid groceries = await AddLineAsync(client, year, payer, food.Id, "Groceries");
        Guid water = await AddLineAsync(client, year, payer, utilities.Id, "Water");

        HttpResponseMessage user = await client.GetAsync("/auth/user", Cancellation);
        using JsonDocument document = JsonDocument.Parse(await user.Content.ReadAsStringAsync(Cancellation));
        Guid member = Guid.Parse(document.RootElement.GetProperty("id").GetString()!);
        return new Shop(year, groceries, water, utilities.Id, member, factory, client);
    }

    private static async Task<CategoryDto> AddCategoryAsync(HttpClient client, int year, AddCategoryRequest request)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/budgets/{year}/categories", request, Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CategoryDto>(Cancellation))!;
    }

    private static async Task<Guid> AddLineAsync(HttpClient client, int year, User payer, Guid categoryId, string name)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/budgets/{year}/lines",
            new AddLineRequest(categoryId, name, LineDirection.Expense, LineType.Variable, [new PayerDto(payer.Id.Value, 100)], new BeneficiaryDto(Household: true)),
            Cancellation);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LineDto>(Cancellation))!.Id;
    }

    private Task<int> ReceiptsStoredAsync(Guid id) => CountAsync("SELECT count(*) FROM financial.receipts WHERE id = @id", id);

    private Task<int> PhotosStoredAsync(Guid id) => CountAsync("SELECT count(*) FROM financial.receipt_photos WHERE receipt_id = @id", id);

    private async Task<int> CountAsync(string sql, Guid id)
    {
        await using NpgsqlConnection connection = new(fixture.ConnectionString);
        await connection.OpenAsync(Cancellation);
        await using NpgsqlCommand count = connection.CreateCommand();
        count.CommandText = sql;
        count.Parameters.AddWithValue("id", id);
        return Convert.ToInt32(await count.ExecuteScalarAsync(Cancellation));
    }

    private static async Task<int> PaymentsStoredAsync(Shop shop)
    {
        using IServiceScope scope = shop.Factory.Services.CreateScope();
        IBudgetContext context = scope.ServiceProvider.GetRequiredService<IBudgetContext>();
        return await context.Payments.CountAsync(payment => payment.Date.Year == shop.Year, Cancellation);
    }
}
