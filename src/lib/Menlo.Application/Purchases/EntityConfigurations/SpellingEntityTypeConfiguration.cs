using Menlo.Application.Common;
using Menlo.Lib.Purchases.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Purchases.EntityConfigurations;

public sealed class SpellingEntityTypeConfiguration : IEntityTypeConfiguration<Spelling>
{
    public void Configure(EntityTypeBuilder<Spelling> builder)
    {
        builder.ToTable("spellings", "purchases");

        builder.HasKey(spelling => spelling.Id);

        builder.Property(spelling => spelling.Id)
            .ValueGeneratedNever();

        builder.Property(spelling => spelling.ShopKey)
            .IsRequired();

        builder.Property(spelling => spelling.Text)
            .IsRequired();

        builder.Property(spelling => spelling.ComparedText)
            .IsRequired();

        builder.Property(spelling => spelling.ProductId)
            .IsRequired(false);

        builder.Property(spelling => spelling.AddedProduct)
            .IsRequired();

        builder.Property(spelling => spelling.AddedGroup)
            .IsRequired();

        builder.Ignore(spelling => spelling.Key);

        // One answer for each text at a shop: of two members who answer at the same time, the first one counts
        builder.HasIndex(spelling => new { spelling.ShopKey, spelling.Text })
            .IsUnique();

        // Only a GiST index can give the closest texts first
        builder.HasIndex(spelling => spelling.ComparedText)
            .HasMethod("gist")
            .HasOperators("gist_trgm_ops")
            .HasFilter("product_id IS NOT NULL");

        builder.HasOne<Product>()
            .WithMany()
            .HasForeignKey(spelling => spelling.ProductId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasAuditInfo(spelling => spelling.AuditInfo);
    }
}
