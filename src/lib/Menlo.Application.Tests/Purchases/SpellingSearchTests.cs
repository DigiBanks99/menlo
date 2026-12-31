using Menlo.Application.Common;
using Menlo.Application.Tests.Fixtures;
using Menlo.Lib.Purchases;
using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.ValueObjects;
using Menlo.Lib.Statements.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using System.Diagnostics;

namespace Menlo.Application.Tests.Purchases;

/// <summary>
/// Finding likely products by spelling. Each test's products are rolled back, so no other test finds them.
/// </summary>
[ClassDataSource<PersistenceFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel("Persistence")]
public sealed class SpellingSearchTests(PersistenceFixture fixture)
{
    private const string PickNPay = "Pick n Pay";
    private const string Spar = "Spar";

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public Task AProductIsFoundByHowAnotherShopSpellsItOrByItsName() => WithAsync(async (context, search) =>
    {
        ProductGroup group = ProductGroup.Create("Spreads and jam").Value;
        Product known = Product.Create("Konfyt", group.Id).Value;
        Product named = Product.Create("Tomato preserve", null).Value;
        context.AddRange(group, known, named, Product.Create("Bread", null).Value, Spelled(known, PickNPay, "PNP TOM PRSV 450G"));
        await context.SaveChangesAsync(Cancellation);

        IReadOnlyList<LikelyProduct> found = await search.FindAsync("CHK TOMATO PRESRV", Cancellation);

        found.Select(product => (product.Name, product.Group)).ShouldBe([("Tomato preserve", null), ("Konfyt", "Spreads and jam")]);
        found.ShouldAllBe(product => product.Score > 0 && product.Score < 1);
    });

    [Test]
    public Task AProductWithManySpellingsShowsOnceWithItsBestScore() => WithAsync(async (context, search) =>
    {
        Product milk = Product.Create("Melk", null).Value;
        Product shake = Product.Create("Milkshake", null).Value;
        context.AddRange(milk, shake, Spelled(milk, PickNPay, "PNP FC MILK 2L"), Spelled(milk, Spar, "SPAR FULL CREAM MILK"));
        context.AddRange(Enumerable.Range(1, 120).Select(number => Spelled(milk, $"Shop {number}", $"FC MILK {number}")));
        await context.SaveChangesAsync(Cancellation);

        IReadOnlyList<LikelyProduct> found = await search.FindAsync("CHK FC MILK 1L", Cancellation);

        found.Select(product => product.Name).ShouldBe(["Melk", "Milkshake"]);
        found[0].Score.ShouldBe(1);
    });

    [Test]
    public Task ATextLikeNoOtherOrOnlyLikeWhatIsNoProductFindsNothing() => WithAsync(async (context, search) =>
    {
        Product milk = Product.Create("Milk", null).Value;
        context.AddRange(milk, Spelled(milk, PickNPay, "FC MILK"), Spelled(null, PickNPay, "CARRIER BAG"));
        await context.SaveChangesAsync(Cancellation);

        (await search.FindAsync("QUXX 24", Cancellation)).ShouldBeEmpty();
        (await search.FindAsync("CARRIER BAG", Cancellation)).ShouldBeEmpty();
    });

    [Test]
    public Task TheTenBestAreFoundQuicklyAmongThousandsOfSpellings() => WithAsync(async (context, search) =>
    {
        await context.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO purchases.products (id, name)
             SELECT md5('product' || n)::uuid, 'Product ' || md5(n::text) FROM generate_series(1, 2000) AS n;
             INSERT INTO purchases.spellings (id, shop_key, text, compared_text, product_id, added_product, added_group)
             SELECT gen_random_uuid(), 'shop' || n % 8, words.text, words.text, md5('product' || (n % 2000 + 1))::uuid, false, false
             FROM generate_series(1, 13000) AS n,
                  LATERAL (SELECT (ARRAY['TOM', 'PRSV', 'BRN', 'BREAD', 'MILK', 'CHOC', 'ORNG', 'CHKN', 'RICE'])[n % 9 + 1] || ' ' || upper(left(md5(n::text), 7)) AS text) AS words;
             """,
            Cancellation);
        await search.FindAsync("PNP WARM UP", Cancellation);

        long started = Stopwatch.GetTimestamp();
        IReadOnlyList<LikelyProduct> found = await search.FindAsync("CHK TOMATO PRESRV", Cancellation);
        TimeSpan taken = Stopwatch.GetElapsedTime(started);

        found.Count.ShouldBe(10);
        found.Select(product => product.Score).ShouldBeInOrder(SortDirection.Descending);
        taken.ShouldBeLessThan(TimeSpan.FromMilliseconds(200));
    });

    private static Spelling Spelled(Product? product, string shop, string text) =>
        Spelling.Of(SpellingKey.Of(MerchantKey.Of(shop), text), product?.Id);

    private async Task WithAsync(Func<MenloDbContext, IProductSearch, Task> test)
    {
        await using AsyncServiceScope scope = fixture.Services.CreateAsyncScope();
        MenloDbContext context = scope.ServiceProvider.GetRequiredService<MenloDbContext>();
        await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(Cancellation);

        await test(context, scope.ServiceProvider.GetRequiredService<IProductSearch>());
    }
}
