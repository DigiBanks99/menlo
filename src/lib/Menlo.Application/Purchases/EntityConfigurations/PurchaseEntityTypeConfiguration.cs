using Menlo.Application.Common;
using Menlo.Application.Common.ValueConverters;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Purchases.Entities;
using Menlo.Lib.Purchases.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using System.Text.Json;

namespace Menlo.Application.Purchases.EntityConfigurations;

public sealed class PurchaseEntityTypeConfiguration : IEntityTypeConfiguration<Purchase>
{
    public void Configure(EntityTypeBuilder<Purchase> builder)
    {
        builder.ToTable("purchases", "purchases");

        builder.HasKey(purchase => purchase.Id);

        builder.Property(purchase => purchase.Id)
            .ValueGeneratedNever();

        builder.Property(purchase => purchase.PaymentId)
            .IsRequired();

        // The database deletes a purchase with its payment, however the payment goes
        builder.HasOne<Payment>()
            .WithOne()
            .HasForeignKey<Purchase>(purchase => purchase.PaymentId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Property(purchase => purchase.Source)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(purchase => purchase.Shop)
            .IsRequired(false);

        builder.Property(purchase => purchase.ShopKey)
            .IsRequired(false);

        builder.Property(purchase => purchase.Date)
            .IsRequired();

        builder.HasIndex(purchase => purchase.Date);

        builder.Property(purchase => purchase.IsRefund)
            .IsRequired();

        builder.Property(purchase => purchase.Total)
            .HasRandAmount()
            .IsRequired();

        // Only ever read and written whole
        builder.Property(purchase => purchase.Discounts)
            .HasColumnType("jsonb")
            .HasConversion(
                discounts => JsonSerializer.Serialize(discounts.Select(DiscountDto.From), JsonSerializerOptions.Default),
                json => ToDiscounts(json),
                new ValueComparer<IReadOnlyList<PurchaseDiscount>>(
                    (left, right) => left!.SequenceEqual(right!),
                    discounts => discounts.Aggregate(0, HashCode.Combine),
                    discounts => discounts))
            .HasDefaultValueSql("'[]'::jsonb")
            .IsRequired();

        builder.HasMany(purchase => purchase.Items)
            .WithOne()
            .HasForeignKey(item => item.PurchaseId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Cascade);

        // A purchase is always loaded with its items
        builder.Navigation(purchase => purchase.Items)
            .HasField("_items")
            .UsePropertyAccessMode(PropertyAccessMode.Field)
            .AutoInclude();

        builder.HasAuditInfo(purchase => purchase.AuditInfo);
    }

    private static PurchaseDiscount[] ToDiscounts(string json) =>
        [.. JsonSerializer.Deserialize<List<DiscountDto>>(json, JsonSerializerOptions.Default)!.Select(discount => discount.ToDiscount())];

    private sealed record DiscountDto(string? Text, decimal Amount)
    {
        public static DiscountDto From(PurchaseDiscount discount) => new(discount.Text, discount.Amount.Amount);

        public PurchaseDiscount ToDiscount() => new(Text, Money.Create(Amount, Payment.Currency).Value);
    }
}
