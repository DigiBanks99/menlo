using Menlo.Lib.Budget.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Budget.EntityConfigurations;

public sealed class BeneficiaryTagEntityTypeConfiguration : IEntityTypeConfiguration<BeneficiaryTag>
{
    public void Configure(EntityTypeBuilder<BeneficiaryTag> builder)
    {
        builder.ToTable("beneficiary_tags", "budget");

        builder.HasKey(tag => tag.Id);

        builder.Property(tag => tag.Id)
            .ValueGeneratedNever();

        builder.Property(tag => tag.Name)
            .IsRequired()
            .HasMaxLength(BeneficiaryTag.MaxNameLength);

        builder.Property(tag => tag.CreatedBy)
            .IsRequired(false);

        builder.Property(tag => tag.CreatedAt)
            .IsRequired(false);

        builder.Property(tag => tag.ModifiedBy)
            .IsRequired(false);

        builder.Property(tag => tag.ModifiedAt)
            .IsRequired(false);
    }
}
