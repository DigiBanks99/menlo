using Menlo.Application.Common;
using Menlo.Application.Common.ValueConverters;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Budget.EntityConfigurations;

public sealed class FoldedProposalChangeEntityTypeConfiguration : IEntityTypeConfiguration<FoldedProposalChange>
{
    private const int PercentPrecision = 9;
    private const int PercentScale = 4;

    public void Configure(EntityTypeBuilder<FoldedProposalChange> builder)
    {
        builder.ToTable("folded_proposal_changes", "budget", table =>
            table.HasCheckConstraint("ck_folded_proposal_changes_percent_or_amount",
                "CASE WHEN kind = 'TriggeredPayers' THEN percent IS NULL AND amount IS NULL ELSE (percent IS NULL) <> (amount IS NULL) END"));

        builder.HasKey(change => change.Id);

        builder.Property(change => change.Id)
            .ValueGeneratedNever();

        builder.Property(change => change.BudgetId)
            .IsRequired();

        // The record goes with the proposal copy it was dismissed from, and with the folded trigger it followed
        builder.Property(change => change.ProposalId)
            .IsRequired();

        builder.HasOne<Proposal>()
            .WithMany()
            .HasForeignKey(change => change.ProposalId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Property(change => change.FoldedTriggerId)
            .IsRequired();

        builder.HasOne<FoldedTrigger>()
            .WithMany()
            .HasForeignKey(change => change.FoldedTriggerId)
            .OnDelete(DeleteBehavior.Cascade);

        // A line of the budget, or a new line staged in the same proposal, so no foreign key
        builder.Property(change => change.LineId)
            .IsRequired();

        builder.Property(change => change.Position)
            .IsRequired();

        builder.Property(change => change.Percent)
            .HasPrecision(PercentPrecision, PercentScale)
            .IsRequired(false);

        builder.Property(change => change.Amount)
            .HasRandAmount()
            .IsRequired(false);

        builder.Property(change => change.Kind)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();

        builder.HasOne<RentalUnit>()
            .WithMany()
            .HasForeignKey(change => change.RentalUnitId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.OwnsMany(change => change.Payers, payers =>
        {
            payers.ToTable("folded_proposal_change_payers", "budget");
            payers.WithOwner().HasForeignKey("FoldedProposalChangeId");
            payers.HasKey("FoldedProposalChangeId", nameof(Payer.UserId)).HasName("pk_folded_proposal_change_payers");
            payers.Property(payer => payer.Percent).IsRequired();
            payers.HasOne<User>().WithMany().HasForeignKey(payer => payer.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.HasAuditInfo(change => change.AuditInfo);
    }
}
