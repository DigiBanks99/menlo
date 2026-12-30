using Menlo.Application.Common;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Receipts.Entities;
using Menlo.Lib.Receipts.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using System.Text.Json;

namespace Menlo.Application.Receipts.EntityConfigurations;

public sealed class ReceiptEntityTypeConfiguration : IEntityTypeConfiguration<Receipt>
{
    public void Configure(EntityTypeBuilder<Receipt> builder)
    {
        builder.ToTable("receipts", "financial");

        builder.HasKey(r => r.Id);

        builder.Property(r => r.Id)
            .ValueGeneratedNever();

        builder.Property(r => r.Year)
            .IsRequired();

        builder.Property(r => r.TakenBy)
            .IsRequired();

        builder.Property(r => r.TakenAt)
            .IsRequired();

        builder.Property(r => r.BudgetView)
            .HasMaxLength(500)
            .IsRequired(false);

        builder.Property(r => r.Status)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(r => r.Attempts)
            .HasDefaultValue(0)
            .IsRequired();

        // What was read, as JSONB: it is only ever read and replaced whole
        builder.Property(r => r.Reading)
            .HasColumnType("jsonb")
            .HasConversion(
                reading => JsonSerializer.Serialize(ReadingDto.From(reading!), JsonSerializerOptions.Default),
                json => JsonSerializer.Deserialize<ReadingDto>(json, JsonSerializerOptions.Default)!.ToReading())
            .IsRequired(false);

        builder.HasMany(r => r.Photos)
            .WithOne()
            .HasForeignKey(p => p.ReceiptId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(r => r.Photos)
            .HasField("_photos")
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasAuditInfo(r => r.AuditInfo);

        // The list for a year, and the reading worker taking the oldest waiting receipt
        builder.HasIndex(r => new { r.Year, r.TakenAt })
            .HasDatabaseName("ix_receipts_year_taken_at");

        builder.HasIndex(r => new { r.Status, r.TakenAt })
            .HasDatabaseName("ix_receipts_status_taken_at");
    }

    private sealed record ReadingDto(
        MoneyDto? Total,
        DateOnly? Date,
        string? Merchant,
        bool? IsRefund,
        List<LineDto> Lines,
        int? UnreadLines,
        bool? SawMoreThanOneTotal,
        List<SplitDto>? Splits = null,
        List<DiscountDto>? Discounts = null)
    {
        public static ReadingDto From(ReceiptReading reading) => new(
            MoneyDto.From(reading.Total),
            reading.Date,
            reading.Merchant,
            reading.IsRefund,
            [.. reading.Lines.Select(LineDto.From)],
            reading.UnreadLines,
            reading.SawMoreThanOneTotal,
            [.. reading.Splits.Select(SplitDto.From)],
            [.. reading.Discounts.Select(DiscountDto.From)]);

        public ReceiptReading ToReading() => new(
            Total?.ToMoney(),
            Date,
            Merchant,
            IsRefund,
            [.. (Lines ?? []).Select(line => line.ToLine())],
            UnreadLines,
            SawMoreThanOneTotal)
        {
            Splits = [.. (Splits ?? []).Select(split => split.ToSplit())],
            Discounts = [.. (Discounts ?? []).Select(discount => discount.ToDiscount())]
        };
    }

    private sealed record SplitDto(Guid? LineId, Guid? CategoryId, MoneyDto Amount, List<LineDto> Items)
    {
        public static SplitDto From(ProposedSplit split) => new(
            split.LineId?.Value,
            split.CategoryId?.Value,
            MoneyDto.From(split.Amount)!,
            [.. split.Items.Select(LineDto.From)]);

        public ProposedSplit ToSplit() => new(
            LineId is { } line ? new LineId(line) : null,
            CategoryId is { } category ? new CategoryId(category) : null,
            Amount.ToMoney(),
            [.. (Items ?? []).Select(item => item.ToLine())]);
    }

    private sealed record LineDto(string? Description, MoneyDto? Amount, MoneyDto? Discount = null)
    {
        public static LineDto From(ReceiptLine line) =>
            new(line.Description, MoneyDto.From(line.Amount), MoneyDto.From(line.Discount));

        public ReceiptLine ToLine() => new(Description, Amount?.ToMoney(), Discount?.ToMoney());
    }

    private sealed record DiscountDto(string? Text, MoneyDto Amount)
    {
        public static DiscountDto From(ReceiptDiscount discount) => new(discount.Text, MoneyDto.From(discount.Amount)!);

        public ReceiptDiscount ToDiscount() => new(Text, Amount.ToMoney());
    }

    private sealed record MoneyDto(decimal Amount, string Currency)
    {
        public static MoneyDto? From(Money? money) =>
            money is { } value ? new MoneyDto(value.Amount, value.Currency) : null;

        public Money ToMoney() => Money.Create(Amount, Currency).Value;
    }
}
