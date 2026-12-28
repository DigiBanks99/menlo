using Menlo.Application.Common;
using Menlo.Lib.Statements.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Statements.EntityConfigurations;

public sealed class StatementEntityTypeConfiguration : IEntityTypeConfiguration<Statement>
{
    public void Configure(EntityTypeBuilder<Statement> builder)
    {
        builder.ToTable("statements", "financial");

        builder.HasKey(s => s.Id);

        builder.Property(s => s.Id)
            .ValueGeneratedNever();

        builder.Property(s => s.MemberId)
            .IsRequired();

        builder.Property(s => s.Layout)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(s => s.UploadedBy)
            .IsRequired();

        builder.Property(s => s.UploadedAt)
            .IsRequired();

        builder.Property(s => s.FirstDay);

        builder.Property(s => s.LastDay);

        // Every change to a statement or its rows moves it, so of two saves on the same version one is refused
        builder.Property(s => s.Version)
            .IsConcurrencyToken()
            .IsRequired();

        builder.Property(s => s.Suggestions)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(s => s.SuggestionTimeouts)
            .IsRequired();

        builder.Ignore(s => s.HasPeriod);
        builder.Ignore(s => s.IsFinished);
        builder.Ignore(s => s.CanBeDiscarded);

        builder.HasMany(s => s.Rows)
            .WithOne()
            .HasForeignKey(r => r.StatementId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(s => s.Rows)
            .HasField("_rows")
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasAuditInfo(s => s.AuditInfo);

        // The list, newest first
        builder.HasIndex(s => s.UploadedAt)
            .HasDatabaseName("ix_statements_uploaded_at");
    }
}
