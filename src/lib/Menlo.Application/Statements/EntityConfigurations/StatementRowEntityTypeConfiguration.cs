using Menlo.Application.Common.ValueConverters;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Statements.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Statements.EntityConfigurations;

public sealed class StatementRowEntityTypeConfiguration : IEntityTypeConfiguration<StatementRow>
{
    /// <summary>The name of the unique index that keeps a payment to one row.</summary>
    public const string PaymentIndexName = "ix_statement_rows_payment_id";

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

        builder.Property(r => r.Merchant)
            .HasColumnName("merchant_key")
            .HasMaxLength(StatementRow.MaxTextLength);

        builder.Property(r => r.Decision)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(r => r.Chosen)
            .HasConversion<string>()
            .HasMaxLength(20);

        builder.Property(r => r.Kind)
            .HasConversion<string>()
            .HasMaxLength(20);

        builder.Property(r => r.Note)
            .HasMaxLength(Payment.MaxNoteLength);

        // No foreign key: a suggested line that was removed is left out when the statement is shown
        builder.Property(r => r.SuggestedLineId);

        builder.Property(r => r.WasAskedAbout)
            .IsRequired();

        // No foreign key: the row keeps its decision when the payment is removed later
        builder.Property(r => r.PaymentId);

        builder.HasIndex(r => r.PaymentId)
            .IsUnique()
            .HasDatabaseName(PaymentIndexName);

        // Finds the last decision about a merchant
        builder.HasIndex(r => r.Merchant)
            .HasDatabaseName("ix_statement_rows_merchant_key");

        builder.Ignore(r => r.IsDecided);
        builder.Ignore(r => r.IsConfirmed);
        builder.Ignore(r => r.Alike);
        builder.Ignore(r => r.Choice);
        builder.Ignore(r => r.Payment);

        builder.HasMany(r => r.Splits)
            .WithOne()
            .HasForeignKey(split => new { split.StatementId, split.Position })
            .IsRequired()
            .OnDelete(DeleteBehavior.Cascade);

        // A row is always loaded with its splits
        builder.Navigation(r => r.Splits)
            .HasField("_splits")
            .UsePropertyAccessMode(PropertyAccessMode.Field)
            .AutoInclude();
    }
}
