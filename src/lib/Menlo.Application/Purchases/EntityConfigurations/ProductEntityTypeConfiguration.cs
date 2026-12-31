using Menlo.Application.Common;
using Menlo.Lib.Purchases.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Purchases.EntityConfigurations;

public sealed class ProductEntityTypeConfiguration : IEntityTypeConfiguration<Product>
{
    /// <summary>
    /// The name of the unique index that keeps a product's name its own, ignoring case. It is an expression index on
    /// <c>lower(name)</c>, which the migration makes in SQL.
    /// </summary>
    public const string NameIndexName = "ix_products_name";

    public void Configure(EntityTypeBuilder<Product> builder)
    {
        builder.ToTable("products", "purchases");

        builder.HasKey(product => product.Id);

        builder.Property(product => product.Id)
            .ValueGeneratedNever();

        builder.Property(product => product.Name)
            .IsRequired()
            .HasMaxLength(Product.MaxNameLength);

        builder.HasIndex(product => product.Name)
            .HasMethod("gist")
            .HasOperators("gist_trgm_ops")
            .HasDatabaseName("ix_products_name_similarity");

        builder.Property(product => product.GroupId)
            .IsRequired(false);

        builder.HasOne<ProductGroup>()
            .WithMany()
            .HasForeignKey(product => product.GroupId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasAuditInfo(product => product.AuditInfo);
    }
}
