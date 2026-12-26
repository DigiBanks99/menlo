using Menlo.Application.Common;
using Menlo.Application.Common.ValueConverters;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Budget.EntityConfigurations;

public sealed class ProposalChangeEntityTypeConfiguration : IEntityTypeConfiguration<ProposalChange>
{
    private const int EnumColumnLength = 20;
    private const int PercentPrecision = 9;
    private const int PercentScale = 4;

    public void Configure(EntityTypeBuilder<ProposalChange> builder)
    {
        // One table holds every kind: a kind fills only its own columns, and the budget keeps the rest of the rules
        builder.ToTable("proposal_changes", "budget", table =>
        {
            table.HasCheckConstraint("ck_proposal_changes_percent_or_amount", "percent IS NULL OR amount IS NULL");
            table.HasCheckConstraint("ck_proposal_changes_month", "month IS NULL OR month BETWEEN 1 AND 12");
            table.HasCheckConstraint("ck_proposal_changes_has_months", "months IS NULL OR cardinality(months) > 0");
            table.HasCheckConstraint(
                "ck_proposal_changes_percentage_range", "percentage_rate IS NULL OR (percentage_rate >= 0 AND percentage_rate <= 100)");

            // A percentage follows a line or a payslip's gross, never both and never neither; one that clears has none of the three
            table.HasCheckConstraint(
                "ck_proposal_changes_percentage_base",
                "(percentage_rate IS NULL AND percentage_base_line_id IS NULL AND percentage_base_payslip_id IS NULL) "
                + "OR (percentage_rate IS NOT NULL AND (percentage_base_line_id IS NULL) <> (percentage_base_payslip_id IS NULL))");
        });

        builder.HasKey(change => change.Id);

        builder.Property(change => change.Id)
            .ValueGeneratedNever();

        builder.Property(change => change.ProposalId)
            .IsRequired();

        builder.Property(change => change.Kind)
            .HasConversion<string>()
            .HasMaxLength(EnumColumnLength);

        builder.Property(change => change.Position)
            .IsRequired();

        // A line of the budget, or a new line staged in the same proposal, so no foreign key; the budget keeps it right
        builder.Property(change => change.LineId)
            .IsRequired(false);

        builder.Property(change => change.Month)
            .IsRequired(false);

        builder.Property(change => change.Months)
            .HasField("_months")
            .IsRequired(false);

        builder.Property(change => change.Amount)
            .HasRandAmount()
            .IsRequired(false);

        // A trigger of the budget, or a new trigger staged in the same proposal, so no foreign key, as for the line above
        builder.Property(change => change.TriggerId)
            .IsRequired(false);

        builder.Property(change => change.TriggerName)
            .HasMaxLength(Trigger.MaxNameLength)
            .IsRequired(false);

        builder.Property(change => change.Percent)
            .HasPrecision(PercentPrecision, PercentScale)
            .IsRequired(false);

        builder.Property(change => change.RentalUnitId)
            .IsRequired(false);

        builder.HasOne<RentalUnit>()
            .WithMany()
            .HasForeignKey(change => change.RentalUnitId)
            .OnDelete(DeleteBehavior.NoAction);

        // What a removal names can go from the plan by itself, so no foreign key; the budget takes the removal out then
        builder.Property(change => change.RemovedKind)
            .HasConversion<string>()
            .HasMaxLength(EnumColumnLength)
            .IsRequired(false);

        builder.Property(change => change.RemovedId)
            .IsRequired(false);

        builder.Property(change => change.PercentageRate)
            .HasPrecision(PercentPrecision, PercentScale)
            .IsRequired(false);

        // A line of the budget, or a new line staged in the same proposal, so no foreign key, as for the line above
        builder.Property(change => change.PercentageBaseLineId)
            .IsRequired(false);

        builder.Property(change => change.PercentageBasePayslipId)
            .IsRequired(false);

        builder.HasOne<Payslip>()
            .WithMany()
            .HasForeignKey(change => change.PercentageBasePayslipId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.Property(change => change.CategoryId)
            .IsRequired(false);

        builder.HasOne<Category>()
            .WithMany()
            .HasForeignKey(change => change.CategoryId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.Property(change => change.LineName)
            .HasMaxLength(Line.MaxNameLength)
            .IsRequired(false);

        builder.Property(change => change.Direction)
            .HasConversion<string>()
            .HasMaxLength(EnumColumnLength)
            .IsRequired(false);

        builder.Property(change => change.LineType)
            .HasConversion<string>()
            .HasMaxLength(EnumColumnLength)
            .IsRequired(false);

        builder.Property(change => change.CanBeCut)
            .IsRequired();

        builder.Property(change => change.BeneficiaryKind)
            .HasConversion<string>()
            .HasMaxLength(EnumColumnLength)
            .IsRequired(false);

        builder.Property(change => change.BeneficiaryMemberId)
            .IsRequired(false);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(change => change.BeneficiaryMemberId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Property(change => change.BeneficiaryTagId)
            .IsRequired(false);

        builder.HasOne<BeneficiaryTag>()
            .WithMany()
            .HasForeignKey(change => change.BeneficiaryTagId)
            .OnDelete(DeleteBehavior.Restrict);

        // The payers of a new line belong to the change and are always loaded with it
        builder.OwnsMany(change => change.Payers, payers =>
        {
            payers.ToTable("proposal_change_payers", "budget");
            payers.WithOwner().HasForeignKey("ProposalChangeId");
            payers.HasKey("ProposalChangeId", nameof(Payer.UserId)).HasName("pk_proposal_change_payers");

            payers.Property(payer => payer.UserId)
                .IsRequired();

            payers.Property(payer => payer.Percent)
                .IsRequired();

            payers.HasOne<User>()
                .WithMany()
                .HasForeignKey(payer => payer.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.HasAuditInfo(change => change.AuditInfo);

        builder.Ignore(change => change.Beneficiary);
        builder.Ignore(change => change.NewLineId);
        builder.Ignore(change => change.NewTriggerId);
        builder.Ignore(change => change.Target);
        builder.Ignore(change => change.Removes);
        builder.Ignore(change => change.Aspect);
        builder.Ignore(change => change.Percentage);
    }
}
