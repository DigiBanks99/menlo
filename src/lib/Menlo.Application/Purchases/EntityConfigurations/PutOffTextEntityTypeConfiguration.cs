using Menlo.Lib.Purchases.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Purchases.EntityConfigurations;

public sealed class PutOffTextEntityTypeConfiguration : IEntityTypeConfiguration<PutOffText>
{
    public void Configure(EntityTypeBuilder<PutOffText> builder)
    {
        builder.ToTable("put_off_texts", "purchases");

        builder.HasKey(putOff => new { putOff.ShopKey, putOff.Text });

        builder.Property(putOff => putOff.PutOffAt)
            .IsRequired();
    }
}
