using Menlo.Application.Common;
using Menlo.Lib.Budget.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Budget.EntityConfigurations;

public sealed class FoldedTriggerEntityTypeConfiguration : IEntityTypeConfiguration<FoldedTrigger>
{
    public void Configure(EntityTypeBuilder<FoldedTrigger> builder)
    {
        builder.ToTable("folded_triggers", "budget", table =>
            table.HasCheckConstraint("ck_folded_triggers_expected_month", "expected_month BETWEEN 1 AND 12"));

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

        // The trigger of the year it came from has no foreign key: it may be put back, or its budget may change
        builder.Property(trigger => trigger.SourceTriggerId)
            .IsRequired();

        builder.HasAuditInfo(trigger => trigger.AuditInfo);
    }
}
