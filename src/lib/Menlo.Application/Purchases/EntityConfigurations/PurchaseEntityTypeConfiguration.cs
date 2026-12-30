using Menlo.Application.Common;
using Menlo.Application.Common.ValueConverters;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Purchases.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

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

        builder.Property(purchase => purchase.IsRefund)
            .IsRequired();

        builder.Property(purchase => purchase.Total)
            .HasRandAmount()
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
}
