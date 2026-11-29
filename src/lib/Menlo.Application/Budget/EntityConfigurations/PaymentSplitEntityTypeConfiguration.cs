using Menlo.Application.Common.ValueConverters;
using Menlo.Lib.Budget.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Budget.EntityConfigurations;

public sealed class PaymentSplitEntityTypeConfiguration : IEntityTypeConfiguration<PaymentSplit>
{
    public void Configure(EntityTypeBuilder<PaymentSplit> builder)
    {
        builder.ToTable("payment_splits", "budget", table =>
            table.HasCheckConstraint("ck_payment_splits_one_target", "(line_id IS NULL) <> (category_id IS NULL)"));

        builder.HasKey(split => split.Id);

        builder.Property(split => split.Id)
            .ValueGeneratedNever();

        builder.Property(split => split.PaymentId)
            .IsRequired();

        // A split is on a line or, unsorted, on a lowest-level category. A line or category with splits on it can't be
        // removed until they are moved or removed
        builder.Property(split => split.LineId)
            .IsRequired(false);

        builder.HasOne<Line>()
            .WithMany()
            .HasForeignKey(split => split.LineId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Property(split => split.CategoryId)
            .IsRequired(false);

        builder.HasOne<Category>()
            .WithMany()
            .HasForeignKey(split => split.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Property(split => split.Amount)
            .HasConversion<RandMoneyValueConverter>()
            .HasColumnType("numeric(18,2)")
            .IsRequired();

        // A line's or a category's actual for a month sums its splits
        builder.HasIndex(split => split.LineId)
            .HasDatabaseName("ix_payment_splits_line_id");

        builder.HasIndex(split => split.CategoryId)
            .HasDatabaseName("ix_payment_splits_category_id");

        builder.Ignore(split => split.IsUnsorted);
    }
}
