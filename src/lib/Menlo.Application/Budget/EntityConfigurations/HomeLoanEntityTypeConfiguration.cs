using Menlo.Application.Common;
using Menlo.Application.Common.ValueConverters;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Budget.EntityConfigurations;

public sealed class HomeLoanEntityTypeConfiguration : IEntityTypeConfiguration<HomeLoan>
{
    private const int PercentPrecision = 5;
    private const int PercentScale = 2;

    public void Configure(EntityTypeBuilder<HomeLoan> builder)
    {
        builder.ToTable("home_loans", "budget", table =>
        {
            table.HasCheckConstraint("ck_home_loans_owed", "owed > 0 OR (is_carried_over AND owed = 0)");
            table.HasCheckConstraint("ck_home_loans_months_left", $"months_left >= 1 AND months_left <= {HomeLoan.MaxMonthsLeft}");
        });

        builder.HasKey(loan => loan.Id);

        builder.Property(loan => loan.Id)
            .ValueGeneratedNever();

        builder.Property(loan => loan.BudgetId)
            .IsRequired();

        builder.Property(loan => loan.Owed)
            .HasRandAmount();

        builder.Property(loan => loan.OwedAtEndOf)
            .IsRequired();

        builder.Property(loan => loan.MonthsLeft)
            .IsRequired();

        // The lines are lines of the same budget, which refuses to remove one while the loan uses it
        builder.Property(loan => loan.InterestLineId)
            .IsRequired();

        builder.Property(loan => loan.CapitalLineId)
            .IsRequired();

        builder.Property(loan => loan.ExtraPaymentsLineId)
            .IsRequired(false);

        builder.Property(loan => loan.HomeownersInsuranceLineId)
            .IsRequired(false);

        builder.Property(loan => loan.BondInsuranceLineId)
            .IsRequired(false);

        builder.Property(loan => loan.MonthlyFeeLineId)
            .IsRequired(false);

        builder.Property(loan => loan.IsCarriedOver)
            .IsRequired();

        // The rates are copied from the global variables when the loan is planned, one for a date
        builder.OwnsMany(loan => loan.Rates, rates =>
        {
            rates.ToTable("home_loan_rates", "budget", table =>
                table.HasCheckConstraint("ck_home_loan_rates_percent", "percent >= 0 AND percent <= 100"));
            rates.WithOwner().HasForeignKey("HomeLoanId");
            rates.HasKey("HomeLoanId", nameof(HomeLoanRate.CountsFrom));
            rates.Property(rate => rate.CountsFrom).ValueGeneratedNever();
            rates.Property(rate => rate.Percent).HasPrecision(PercentPrecision, PercentScale).IsRequired();
        });

        builder.OwnsMany(loan => loan.Withdrawals, withdrawals =>
        {
            withdrawals.ToTable("home_loan_withdrawals", "budget", table =>
                table.HasCheckConstraint("ck_home_loan_withdrawals_amount", "amount > 0"));
            withdrawals.WithOwner().HasForeignKey("HomeLoanId");
            withdrawals.HasKey(withdrawal => withdrawal.Id);
            withdrawals.Property(withdrawal => withdrawal.Id).ValueGeneratedNever();
            withdrawals.Property(withdrawal => withdrawal.Date).IsRequired();
            withdrawals.Property(withdrawal => withdrawal.Amount).HasRandAmount();
        });

        builder.Ignore(loan => loan.FirstMonth);
        builder.Ignore(loan => loan.Payments);

        builder.HasAuditInfo(loan => loan.AuditInfo);
    }
}
