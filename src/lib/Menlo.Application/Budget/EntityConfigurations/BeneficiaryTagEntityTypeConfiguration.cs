using Menlo.Application.Common;
using Menlo.Lib.Budget.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Budget.EntityConfigurations;

public sealed class BeneficiaryTagEntityTypeConfiguration : IEntityTypeConfiguration<BeneficiaryTag>
{
    /// <summary>
    /// The name of the unique index that keeps a tag's name its own, ignoring case. It is an expression index on
    /// <c>lower(name)</c>, which the migration makes in SQL.
    /// </summary>
    public const string NameIndexName = "ix_beneficiary_tags_name";

    public void Configure(EntityTypeBuilder<BeneficiaryTag> builder)
    {
        builder.ToTable("beneficiary_tags", "budget");

        builder.HasKey(tag => tag.Id);

        builder.Property(tag => tag.Id)
            .ValueGeneratedNever();

        builder.Property(tag => tag.Name)
            .IsRequired()
            .HasMaxLength(BeneficiaryTag.MaxNameLength);

        builder.HasAuditInfo(tag => tag.AuditInfo);
    }
}
