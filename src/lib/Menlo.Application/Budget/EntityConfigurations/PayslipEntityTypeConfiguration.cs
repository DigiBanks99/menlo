using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Budget.EntityConfigurations;

public sealed class PayslipEntityTypeConfiguration : IEntityTypeConfiguration<Payslip>
{
    /// <summary>
    /// The name of the unique index that keeps a payslip's name its owner's own within a budget, ignoring case. It is
    /// an expression index on <c>(budget_id, owner_id, lower(name))</c>, which the migration makes in SQL.
    /// </summary>
    public const string NameIndexName = "ix_payslips_budget_owner_name";

    public void Configure(EntityTypeBuilder<Payslip> builder)
    {
        builder.ToTable("payslips", "budget");

        builder.HasKey(payslip => payslip.Id);

        builder.Property(payslip => payslip.Id)
            .ValueGeneratedNever();

        builder.Property(payslip => payslip.BudgetId)
            .IsRequired();

        builder.Property(payslip => payslip.OwnerId)
            .IsRequired();

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(payslip => payslip.OwnerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Property(payslip => payslip.Name)
            .IsRequired()
            .HasMaxLength(Payslip.MaxNameLength);

        // The net pay is a line of the budget made with the payslip; the budget removes it with the payslip
        builder.Property(payslip => payslip.NetPayLineId)
            .IsRequired();

        builder.Property(payslip => payslip.CreatedBy)
            .IsRequired(false);

        builder.Property(payslip => payslip.CreatedAt)
            .IsRequired(false);

        builder.Property(payslip => payslip.ModifiedBy)
            .IsRequired(false);

        builder.Property(payslip => payslip.ModifiedAt)
            .IsRequired(false);
    }
}
