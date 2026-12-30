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
