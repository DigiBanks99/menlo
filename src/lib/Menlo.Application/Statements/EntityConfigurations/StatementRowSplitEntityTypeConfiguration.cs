using Menlo.Application.Common.ValueConverters;
using Menlo.Lib.Statements.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Statements.EntityConfigurations;

public sealed class StatementRowSplitEntityTypeConfiguration : IEntityTypeConfiguration<StatementRowSplit>
{
    public void Configure(EntityTypeBuilder<StatementRowSplit> builder)
    {
        builder.ToTable("statement_row_splits", "financial");

        builder.HasKey(s => new { s.StatementId, s.Position, s.Ordinal });

        builder.Property(s => s.Position)
            .ValueGeneratedNever();

        builder.Property(s => s.Ordinal)
            .ValueGeneratedNever();

        // No foreign keys: a removed line or category leaves the decision as it was
        builder.Property(s => s.LineId);

        builder.Property(s => s.CategoryId);

        builder.Property(s => s.Amount)
            .HasRandAmount()
            .IsRequired();
    }
}
