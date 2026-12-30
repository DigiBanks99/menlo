using Menlo.Application.Common;
using Menlo.Lib.Insights;
using Menlo.Lib.Insights.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Insights.EntityConfigurations;

public sealed class KeptTextEntityTypeConfiguration : IEntityTypeConfiguration<KeptText>
{
    // The texts are only ever read or replaced as a whole
    private static readonly ValueComparer<IReadOnlyList<WrittenText>?> NeverChanges = new(
        (one, other) => ReferenceEquals(one, other),
        texts => texts == null ? 0 : texts.GetHashCode(),
        texts => texts);

    public void Configure(EntityTypeBuilder<KeptText> builder)
    {
        builder.ToTable("texts", "insights");

        builder.HasKey(text => text.Id);

        builder.Property(text => text.Id)
            .HasColumnName("hash")
            .HasMaxLength(64)
            .ValueGeneratedNever();

        builder.Property(text => text.Texts)
            .HasConversion(texts => InsightsJson.WriteTexts(texts!), json => InsightsJson.ReadTexts(json), NeverChanges)
            .HasColumnType("jsonb")
            .IsRequired();

        builder.Property(text => text.LastUsedAt)
            .IsRequired();

        builder.HasAuditInfo(text => text.AuditInfo);
    }
}
