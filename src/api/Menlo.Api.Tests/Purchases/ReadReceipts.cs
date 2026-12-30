using Menlo.Application.Receipts;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Receipts.Entities;
using Menlo.Lib.Receipts.ValueObjects;
using Microsoft.Extensions.DependencyInjection;

namespace Menlo.Api.Tests.Purchases;

/// <summary>
/// Puts receipts where the reading worker would have left them.
/// </summary>
internal static class ReadReceipts
{
    /// <summary>A receipt of 14 March with items, each proposed on a line, or on none.</summary>
    public static ReceiptReading Reading(int year, decimal total, params (string? Text, decimal? Price, Guid? Line)[] items)
    {
        ReceiptLine[] lines = [.. items.Select(item => new ReceiptLine(item.Text, item.Price is { } price ? Zar(price) : null))];
        ItemPlacement[] placements = [.. items.Select(item => new ItemPlacement(item.Line is { } line ? new LineId(line) : null, null))];

        return new ReceiptReading(Zar(total), new DateOnly(year, 3, 14), "Pick n Pay", false, lines, 0, false)
        {
            Splits = ProposedSplit.Group(lines, placements)
        };
    }

    /// <summary>
    /// A receipt of R247.95 with R282.95 of items: R20 off the coffee and R15 off the whole receipt. What was paid for the items
    /// is proposed as R200 on one line and R62.95 on another.
    /// </summary>
    public static ReceiptReading Discounted(int year, Guid groceries, Guid household)
    {
        ReceiptLine[] lines =
        [
            new("PNP BRN ONION 1KG", Zar(24.99m)),
            new("PNP GRND COFFEE 250G", Zar(89.99m), Zar(20m)),
            new("PNP TOM PRSV 450G", Zar(105.02m)),
            new("PNP SOFT 2PLY 18", Zar(62.95m))
        ];
        ItemPlacement on = new(new LineId(groceries), null);

        return Reading(year, 247.95m) with
        {
            Lines = lines,
            Discounts = [new("Loyalty discount", Zar(15m))],
            Splits = ProposedSplit.Group(lines, [on, on, on, new(new LineId(household), null)])
        };
    }

    /// <summary>Adds a receipt that was read, ready to check.</summary>
    public static async Task<Guid> AddAsync(IServiceProvider services, int year, Guid member, ReceiptReading reading, byte[]? photo = null, string? view = null)
    {
        using IServiceScope scope = services.CreateScope();
        IReceiptContext context = scope.ServiceProvider.GetRequiredService<IReceiptContext>();
        Receipt receipt = Receipt.Send(year, new UserId(member), new DateTimeOffset(year, 3, 14, 8, 0, 0, TimeSpan.Zero), [photo ?? [1]], view).Value;
        receipt.StartReading();
        receipt.Read(reading);
        context.Receipts.Add(receipt);
        await context.SaveChangesAsync(TestContext.Current!.Execution.CancellationToken);

        return receipt.Id.Value;
    }

    private static Money Zar(decimal amount) => Money.Create(amount, "ZAR").Value;
}
