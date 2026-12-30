using Menlo.Application.Common;
using Menlo.Lib.Insights;
using Menlo.Lib.Insights.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Insights.EntityConfigurations;

public sealed class YearInsightsEntityTypeConfiguration : IEntityTypeConfiguration<YearInsights>
{
    public void Configure(EntityTypeBuilder<YearInsights> builder)
    {
        builder.ToTable("years", "insights");

        builder.HasKey(year => year.Id);

        builder.Property(year => year.Id)
            .HasColumnName("year")
            .ValueGeneratedNever();

        builder.Property(year => year.WorkedOutAt)
            .IsRequired();

        builder.Property(year => year.Fingerprint)
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(year => year.Result)
            .HasConversion(result => InsightsJson.Write(result!), json => InsightsJson.Read(json))
            .HasColumnType("jsonb")
            .IsRequired();

        builder.HasAuditInfo(year => year.AuditInfo);
    }
}
