using Menlo.Application.Common.ValueConverters;
using Menlo.Lib.Budget.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Budget.EntityConfigurations;

public sealed class ProposalEntityTypeConfiguration : IEntityTypeConfiguration<Proposal>
{
    private const int EnumColumnLength = 20;

    public void Configure(EntityTypeBuilder<Proposal> builder)
    {
        builder.ToTable("proposals", "budget");

        builder.HasKey(proposal => proposal.Id);

        builder.Property(proposal => proposal.Id)
            .ValueGeneratedNever();

        builder.Property(proposal => proposal.BudgetId)
            .IsRequired();

        builder.Property(proposal => proposal.Name)
            .IsRequired()
            .HasMaxLength(Proposal.MaxNameLength);

        // What the agent noticed, for a suggestion; all of these are empty for a proposal a member made. The line has no
        // foreign key: the budget removes a line's suggestions with it
        builder.Property(proposal => proposal.Trigger)
            .HasConversion<string>()
            .HasMaxLength(EnumColumnLength)
            .IsRequired(false);

        builder.Property(proposal => proposal.SuggestedLineId)
            .IsRequired(false);

        builder.Property(proposal => proposal.Band)
            .HasConversion<VarianceBandValueConverter>()
            .HasMaxLength(EnumColumnLength)
            .IsRequired(false);

        builder.Property(proposal => proposal.Reason)
            .HasMaxLength(Proposal.MaxReasonLength)
            .IsRequired(false);

        builder.Property(proposal => proposal.WorkedOn)
            .IsRequired();

        builder.Ignore(proposal => proposal.IsSuggestion);

        // Its changes are always loaded with it, and go when it goes
        builder.HasMany(proposal => proposal.Changes)
            .WithOne()
            .HasForeignKey(change => change.ProposalId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(proposal => proposal.Changes)
            .AutoInclude();

        builder.Property(proposal => proposal.CreatedBy)
            .IsRequired(false);

        builder.Property(proposal => proposal.CreatedAt)
            .IsRequired(false);

        builder.Property(proposal => proposal.ModifiedBy)
            .IsRequired(false);

        builder.Property(proposal => proposal.ModifiedAt)
            .IsRequired(false);
    }
}
