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

        builder.Ignore(s => s.HasPeriod);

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
