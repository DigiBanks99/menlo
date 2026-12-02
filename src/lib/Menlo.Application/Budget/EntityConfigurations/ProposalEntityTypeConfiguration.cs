using Menlo.Lib.Budget.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Budget.EntityConfigurations;

public sealed class ProposalEntityTypeConfiguration : IEntityTypeConfiguration<Proposal>
{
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
