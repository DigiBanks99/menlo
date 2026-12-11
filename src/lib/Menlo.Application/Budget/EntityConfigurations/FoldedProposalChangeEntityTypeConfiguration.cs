using Menlo.Application.Common;
using Menlo.Application.Common.ValueConverters;
using Menlo.Lib.Budget.Entities;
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
            table.HasCheckConstraint("ck_folded_proposal_changes_percent_or_amount", "(percent IS NULL) <> (amount IS NULL)"));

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

        builder.HasAuditInfo(change => change.AuditInfo);
    }
}
