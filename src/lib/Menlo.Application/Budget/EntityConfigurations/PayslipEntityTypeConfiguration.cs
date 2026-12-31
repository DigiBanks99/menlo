using Menlo.Application.Common;
using Menlo.Application.Common.ValueConverters;
using Menlo.Lib.Auth.Entities;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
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

    private const int PercentPrecision = 9;
    private const int PercentScale = 4;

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

        // The budget keeps this one of the payslip's tax lines while the payslip has a known tax
        builder.Property(payslip => payslip.KnownTaxLineId)
            .IsRequired(false);

        // The tax of a real payslip, one for a month. Month 0 is December of the year before
        builder.OwnsMany(payslip => payslip.KnownTaxes, known =>
        {
            known.ToTable("payslip_known_taxes", "budget", table =>
            {
                table.HasCheckConstraint("ck_payslip_known_taxes_month", "month BETWEEN 0 AND 12");
                table.HasCheckConstraint("ck_payslip_known_taxes_amounts", "tax >= 0 AND taxable_income >= 0");
                table.HasCheckConstraint("ck_payslip_known_taxes_top_rate", "top_rate >= 0 AND top_rate <= 100");
            });
            known.WithOwner().HasForeignKey("PayslipId");
            known.HasKey("PayslipId", nameof(KnownTax.Month));
            known.Property(tax => tax.Month).ValueGeneratedNever();
            known.Property(tax => tax.Tax).HasRandAmount();
            known.Property(tax => tax.TaxableIncome).HasRandAmount();
            known.Property(tax => tax.TopRate).HasPrecision(PercentPrecision, PercentScale).IsRequired();
        });

        // The earning that plans what is left of the package, while the pay is worked out from one
        builder.Property(payslip => payslip.CashLineId)
            .IsRequired(false);

        builder.Ignore(payslip => payslip.Package);

        // What comes out of the package: a percentage of it or a fixed amount, one row for a line
        builder.OwnsMany(payslip => payslip.Funds, fund =>
        {
            fund.ToTable("payslip_funds", "budget", table =>
            {
                table.HasCheckConstraint("ck_payslip_funds_share", "(percentage IS NULL) <> (amount IS NULL)");
                table.HasCheckConstraint("ck_payslip_funds_percentage", "percentage >= 0 AND percentage <= 100");
                table.HasCheckConstraint("ck_payslip_funds_amount", "amount >= 0");
            });
            fund.WithOwner().HasForeignKey("PayslipId");
            fund.HasKey("PayslipId", nameof(Fund.LineId));
            fund.Property(item => item.LineId).ValueGeneratedNever();
            fund.Property(item => item.Percentage).HasPrecision(PercentPrecision, PercentScale);
            fund.Property(item => item.Amount).HasRandAmount();
            fund.Property(item => item.Position).IsRequired();
            fund.Ignore(item => item.Share);
        });

        // The package of a real payslip, one for a month. Month 0 is December of the year before
        builder.OwnsMany(payslip => payslip.TypedPackages, typed =>
        {
            typed.ToTable("payslip_packages", "budget", table =>
            {
                table.HasCheckConstraint("ck_payslip_packages_month", "month BETWEEN 0 AND 12");
                table.HasCheckConstraint("ck_payslip_packages_amount", "amount > 0");
            });
            typed.WithOwner().HasForeignKey("PayslipId");
            typed.HasKey("PayslipId", nameof(TypedPackage.Month));
            typed.Property(item => item.Month).ValueGeneratedNever();
            typed.Property(item => item.Amount).HasRandAmount();
        });

        builder.HasAuditInfo(payslip => payslip.AuditInfo);
    }
}
