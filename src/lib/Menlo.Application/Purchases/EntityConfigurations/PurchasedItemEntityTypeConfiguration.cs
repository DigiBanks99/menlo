using Menlo.Application.Common.ValueConverters;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Purchases.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Purchases.EntityConfigurations;

public sealed class PurchasedItemEntityTypeConfiguration : IEntityTypeConfiguration<PurchasedItem>
{
    public void Configure(EntityTypeBuilder<PurchasedItem> builder)
    {
        builder.ToTable("purchased_items", "purchases", table =>
            table.HasCheckConstraint("ck_purchased_items_text_or_price", "text IS NOT NULL OR price IS NOT NULL"));

        builder.HasKey(item => new { item.PurchaseId, item.Position });

        builder.Property(item => item.Position)
            .ValueGeneratedNever();

        builder.Property(item => item.Text)
            .IsRequired(false);

        builder.Property(item => item.Size)
            .IsRequired(false);

        builder.Property(item => item.Price)
            .HasRandAmount()
            .IsRequired(false);

        builder.Property(item => item.Discount)
            .HasRandAmount()
            .IsRequired(false);

        builder.Property(item => item.LineId)
            .IsRequired(false);

        // A line can be removed once its payments are moved, and the item then landed on none
        builder.HasOne<Line>()
            .WithMany()
            .HasForeignKey(item => item.LineId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
