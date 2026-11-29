using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Budget.EntityConfigurations;

public sealed class LineEntityTypeConfiguration : IEntityTypeConfiguration<Line>
{
    private const int EnumColumnLength = 20;

    public void Configure(EntityTypeBuilder<Line> builder)
    {
        builder.ToTable("lines", "budget");

        builder.HasKey(line => line.Id);

        builder.Property(line => line.Id)
            .ValueGeneratedNever();

        builder.Property(line => line.BudgetId)
            .IsRequired();

        builder.Property(line => line.CategoryId)
            .IsRequired();

        // A line sits in a lowest-level category of its own budget; the budget keeps that rule
        builder.HasOne<Category>()
            .WithMany()
            .HasForeignKey(line => line.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Property(line => line.Name)
            .IsRequired()
            .HasMaxLength(Line.MaxNameLength);

        builder.Property(line => line.Direction)
            .HasConversion<string>()
            .HasMaxLength(EnumColumnLength);

        builder.Property(line => line.LineType)
            .HasConversion<string>()
            .HasMaxLength(EnumColumnLength);

        builder.Property(line => line.CanBeCut)
            .IsRequired();

        // Only an income line is tied to a rental unit, as utility recovery; the budget keeps that rule
        builder.Property(line => line.RentalUnitId)
            .IsRequired(false);

        builder.HasOne<RentalUnit>()
            .WithMany()
            .HasForeignKey(line => line.RentalUnitId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Property(line => line.BeneficiaryKind)
            .HasConversion<string>()
            .HasMaxLength(EnumColumnLength);

        // Only the column for the beneficiary's kind is filled: a member, a tag, or neither for the household
        builder.Property(line => line.BeneficiaryMemberId)
            .IsRequired(false);

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(line => line.BeneficiaryMemberId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Property(line => line.BeneficiaryTagId)
            .IsRequired(false);

        builder.HasOne<BeneficiaryTag>()
            .WithMany()
            .HasForeignKey(line => line.BeneficiaryTagId)
            .OnDelete(DeleteBehavior.Restrict);

        // The payers belong to the line and are always loaded with it
        builder.OwnsMany(line => line.Payers, payers =>
        {
            payers.ToTable("line_payers", "budget");
            payers.WithOwner().HasForeignKey("LineId");
            payers.HasKey("LineId", nameof(Payer.UserId));

            payers.Property(payer => payer.UserId)
                .IsRequired();

            payers.Property(payer => payer.Percent)
                .IsRequired();

            payers.HasOne<User>()
                .WithMany()
                .HasForeignKey(payer => payer.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Property(line => line.CreatedBy)
            .IsRequired(false);

        builder.Property(line => line.CreatedAt)
            .IsRequired(false);

        builder.Property(line => line.ModifiedBy)
            .IsRequired(false);

        builder.Property(line => line.ModifiedAt)
            .IsRequired(false);

        builder.Ignore(line => line.Beneficiary);
    }
}
