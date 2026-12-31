using Menlo.Lib.Purchases.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Purchases.EntityConfigurations;

public sealed class ItemMatchEntityTypeConfiguration : IEntityTypeConfiguration<ItemMatch>
{
    public void Configure(EntityTypeBuilder<ItemMatch> builder)
    {
        builder.ToTable("item_matches", "purchases");

        builder.HasKey(match => new { match.PurchaseId, match.Position });

        builder.Property(match => match.Position)
            .ValueGeneratedNever();

        builder.HasOne<PurchasedItem>()
            .WithOne()
            .HasForeignKey<ItemMatch>(match => new { match.PurchaseId, match.Position })
            .OnDelete(DeleteBehavior.Cascade);

        builder.Property(match => match.ProductId)
            .IsRequired(false);

        builder.HasOne<Product>()
            .WithMany()
            .HasForeignKey(match => match.ProductId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Property(match => match.Origin)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        // The matching worker must not overwrite what a member said while it was busy. xmin is PostgreSQL's own version of a row
        builder.Property<uint>("xmin")
            .HasColumnType("xid")
            .IsRowVersion();

        // The items that follow a spelling are unsorted again when it goes
        builder.HasOne<Spelling>()
            .WithMany()
            .HasForeignKey(match => match.SpellingId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
