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
    private const int AmountPrecision = 18;
    private const int AmountScale = 2;
    private const int PercentPrecision = 9;
    private const int PercentScale = 4;

    // Amounts are rand, so only the decimal is stored
    private static readonly ValueConverter<Money, decimal> MoneyConverter = new(
        money => money.Amount,
        amount => Money.Create(amount, PlanCalculator.Currency).Value);

    public void Configure(EntityTypeBuilder<ProposalChange> builder)
    {
        // One table holds every kind: a kind fills only its own columns, and the budget keeps the rest of the rules
        builder.ToTable("proposal_changes", "budget", table =>
        {
            table.HasCheckConstraint("ck_proposal_changes_percent_or_amount", "percent IS NULL OR amount IS NULL");
            table.HasCheckConstraint("ck_proposal_changes_month", "month IS NULL OR month BETWEEN 1 AND 12");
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

        builder.Property(change => change.Amount)
            .HasConversion(MoneyConverter)
            .HasPrecision(AmountPrecision, AmountScale)
            .IsRequired(false);

        builder.Property(change => change.TriggerId)
            .IsRequired(false);

        builder.HasOne<Trigger>()
            .WithMany()
            .HasForeignKey(change => change.TriggerId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.Property(change => change.Percent)
            .HasPrecision(PercentPrecision, PercentScale)
            .IsRequired(false);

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

        builder.Property(change => change.CreatedBy)
            .IsRequired(false);

        builder.Property(change => change.CreatedAt)
            .IsRequired(false);

        builder.Property(change => change.ModifiedBy)
            .IsRequired(false);

        builder.Property(change => change.ModifiedAt)
            .IsRequired(false);

        builder.Ignore(change => change.Beneficiary);
        builder.Ignore(change => change.NewLineId);
        builder.Ignore(change => change.Target);
    }
}
