using Menlo.Lib.Purchases.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Purchases.EntityConfigurations;

public sealed class MatchingRunEntityTypeConfiguration : IEntityTypeConfiguration<MatchingRun>
{
    public void Configure(EntityTypeBuilder<MatchingRun> builder)
    {
        builder.ToTable("matching_runs", "purchases");

        builder.HasKey(run => run.Id);

        builder.Property(run => run.Id)
            .ValueGeneratedNever();

        builder.Property(run => run.Model)
            .IsRequired();

        builder.Property(run => run.MinSpellingScore)
            .IsRequired();

        builder.Property(run => run.RuleVersion)
            .IsRequired();
    }
}
