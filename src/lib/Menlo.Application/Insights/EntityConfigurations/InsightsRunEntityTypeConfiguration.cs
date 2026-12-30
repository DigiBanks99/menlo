using Menlo.Application.Common;
using Menlo.Lib.Insights.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Insights.EntityConfigurations;

public sealed class InsightsRunEntityTypeConfiguration : IEntityTypeConfiguration<InsightsRun>
{
    public void Configure(EntityTypeBuilder<InsightsRun> builder)
    {
        builder.ToTable("runs", "insights");

        builder.HasKey(run => run.Id);

        builder.Property(run => run.Id)
            .ValueGeneratedNever();

        builder.Property(run => run.Night);

        builder.Property(run => run.AskedYear);

        builder.Property(run => run.StartedAt)
            .IsRequired();

        builder.Property(run => run.EndedAt)
            .IsRequired();

        builder.Property(run => run.Outcome)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.PrimitiveCollection(run => run.Years)
            .IsRequired();

        builder.HasIndex(run => run.StartedAt);

        builder.HasAuditInfo(run => run.AuditInfo);
    }
}
