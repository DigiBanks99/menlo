using Menlo.Application.Common.ValueConverters;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Application.Budget.EntityConfigurations;

public sealed class PaymentEntityTypeConfiguration : IEntityTypeConfiguration<Payment>
{
    private const int EnumColumnLength = 20;

    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ToTable("payments", "budget");

        builder.HasKey(payment => payment.Id);

        builder.Property(payment => payment.Id)
            .ValueGeneratedNever();

        builder.Property(payment => payment.BudgetId)
            .IsRequired();

        // A payment belongs to the budget of its date's year, and goes with it
        builder.HasOne<BudgetAggregate>()
            .WithMany()
            .HasForeignKey(payment => payment.BudgetId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Property(payment => payment.Kind)
            .HasConversion<string>()
            .HasMaxLength(EnumColumnLength);

        builder.Property(payment => payment.Date)
            .IsRequired();

        builder.Property(payment => payment.Amount)
            .HasConversion<RandMoneyValueConverter>()
            .HasColumnType("numeric(18,2)")
            .IsRequired();

        builder.Property(payment => payment.MemberId)
            .IsRequired();

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(payment => payment.MemberId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Property(payment => payment.Note)
            .HasMaxLength(Payment.MaxNoteLength)
            .IsRequired(false);

        // The splits belong to the payment, are always loaded with it, and are deleted with it
        builder.HasMany(payment => payment.Splits)
            .WithOne()
            .HasForeignKey(split => split.PaymentId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(payment => payment.Splits)
            .HasField("_splits")
            .UsePropertyAccessMode(PropertyAccessMode.Field)
            .AutoInclude();

        builder.Property(payment => payment.CreatedBy)
            .IsRequired(false);

        builder.Property(payment => payment.CreatedAt)
            .IsRequired(false);

        builder.Property(payment => payment.ModifiedBy)
            .IsRequired(false);

        builder.Property(payment => payment.ModifiedAt)
            .IsRequired(false);

        // A budget's payments by date, for the months of a year
        builder.HasIndex(payment => new { payment.BudgetId, payment.Date })
            .HasDatabaseName("ix_payments_budget_id_date");

        builder.Ignore(payment => payment.IsNothingThisMonth);
        builder.Ignore(payment => payment.DomainEvents);
    }
}
