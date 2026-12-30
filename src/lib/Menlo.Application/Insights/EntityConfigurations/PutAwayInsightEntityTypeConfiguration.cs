using Menlo.Application.Common;
using Menlo.Lib.Insights.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Insights.EntityConfigurations;

public sealed class PutAwayInsightEntityTypeConfiguration : IEntityTypeConfiguration<PutAwayInsight>
{
    /// <summary>The index that keeps a story of a year away once.</summary>
    public const string StoryIndexName = "ux_put_away_year_key";

    public void Configure(EntityTypeBuilder<PutAwayInsight> builder)
    {
        builder.ToTable("put_away", "insights");

        builder.HasKey(insight => insight.Id);

        builder.Property(insight => insight.Id)
            .ValueGeneratedNever();

        builder.Property(insight => insight.Year)
            .IsRequired();

        builder.Property(insight => insight.Key)
            .IsRequired();

        builder.Property(insight => insight.Effect)
            .HasColumnType("numeric(18,2)")
            .IsRequired();

        builder.HasIndex(insight => new { insight.Year, insight.Key })
            .IsUnique()
            .HasDatabaseName(StoryIndexName);

        builder.HasAuditInfo(insight => insight.AuditInfo);
    }
}
