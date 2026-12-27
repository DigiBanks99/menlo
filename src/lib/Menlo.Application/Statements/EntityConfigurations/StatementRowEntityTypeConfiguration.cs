using Menlo.Application.Common.ValueConverters;
using Menlo.Lib.Statements.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Statements.EntityConfigurations;

public sealed class StatementRowEntityTypeConfiguration : IEntityTypeConfiguration<StatementRow>
{
    public void Configure(EntityTypeBuilder<StatementRow> builder)
    {
        builder.ToTable("statement_rows", "financial");

        builder.HasKey(r => new { r.StatementId, r.Position });

        builder.Property(r => r.Position)
            .ValueGeneratedNever();

        builder.Property(r => r.IsRead)
            .IsRequired();

        builder.Property(r => r.Text)
            .HasMaxLength(StatementRow.MaxTextLength)
            .IsRequired();

        builder.Property(r => r.Month);

        builder.Property(r => r.Day);

        builder.Ignore(r => r.PrintedDay);

        builder.Property(r => r.Date);

        builder.Property(r => r.Amount)
            .HasRandAmount();

        builder.Property(r => r.Direction)
            .HasConversion<string>()
            .HasMaxLength(20);

        builder.Property(r => r.BalanceAfter)
            .HasRandAmount();

        builder.Property(r => r.BalanceFollows);
    }
}
