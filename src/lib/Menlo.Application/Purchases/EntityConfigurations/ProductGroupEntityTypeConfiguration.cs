using Menlo.Application.Common;
using Menlo.Lib.Purchases.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Purchases.EntityConfigurations;

public sealed class ProductGroupEntityTypeConfiguration : IEntityTypeConfiguration<ProductGroup>
{
    /// <summary>
    /// The name of the unique index that keeps a group's name its own, ignoring case. It is an expression index on
    /// <c>lower(name)</c>, which the migration makes in SQL.
    /// </summary>
    public const string NameIndexName = "ix_product_groups_name";

    public void Configure(EntityTypeBuilder<ProductGroup> builder)
    {
        builder.ToTable("product_groups", "purchases");

        builder.HasKey(group => group.Id);

        builder.Property(group => group.Id)
            .ValueGeneratedNever();

        builder.Property(group => group.Name)
            .IsRequired()
            .HasMaxLength(ProductGroup.MaxNameLength);

        builder.HasAuditInfo(group => group.AuditInfo);
    }
}
