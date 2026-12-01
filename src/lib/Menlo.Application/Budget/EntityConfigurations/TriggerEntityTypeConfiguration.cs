using Menlo.Lib.Budget.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Budget.EntityConfigurations;

public sealed class TriggerEntityTypeConfiguration : IEntityTypeConfiguration<Trigger>
{
    public void Configure(EntityTypeBuilder<Trigger> builder)
    {
        builder.ToTable("triggers", "budget", table =>
            table.HasCheckConstraint("ck_triggers_expected_month", "expected_month BETWEEN 1 AND 12"));

        builder.HasKey(trigger => trigger.Id);

        builder.Property(trigger => trigger.Id)
            .ValueGeneratedNever();

        builder.Property(trigger => trigger.BudgetId)
            .IsRequired();

        builder.Property(trigger => trigger.Name)
            .IsRequired()
            .HasMaxLength(Trigger.MaxNameLength);

        builder.Property(trigger => trigger.ExpectedMonth)
            .IsRequired();

        builder.Property(trigger => trigger.State)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.Property(trigger => trigger.CreatedBy)
            .IsRequired(false);

        builder.Property(trigger => trigger.CreatedAt)
            .IsRequired(false);

        builder.Property(trigger => trigger.ModifiedBy)
            .IsRequired(false);

        builder.Property(trigger => trigger.ModifiedAt)
            .IsRequired(false);
    }
}
