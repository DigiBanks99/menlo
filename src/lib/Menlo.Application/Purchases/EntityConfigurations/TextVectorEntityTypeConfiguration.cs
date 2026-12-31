using Menlo.Lib.Purchases.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Purchases.EntityConfigurations;

public sealed class TextVectorEntityTypeConfiguration : IEntityTypeConfiguration<TextVector>
{
    public void Configure(EntityTypeBuilder<TextVector> builder)
    {
        builder.ToTable("text_vectors", "purchases");

        builder.HasKey(vector => vector.Text);

        builder.Property(vector => vector.Model)
            .IsRequired();

        // The numbers are only ever read or written as a whole
        builder.Property<byte[]>("_numbers")
            .HasColumnName("numbers")
            .IsRequired();
    }
}
