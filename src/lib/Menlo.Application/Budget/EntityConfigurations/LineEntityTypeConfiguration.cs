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

public sealed class LineEntityTypeConfiguration : IEntityTypeConfiguration<Line>
{
    private const int EnumColumnLength = 20;
    private const int PercentPrecision = 9;
    private const int PercentScale = 4;

    public void Configure(EntityTypeBuilder<Line> builder)
    {
        // A payslip line has both a payslip and a kind; every other line has neither
        builder.ToTable("lines", "budget", table =>
        {
            table.HasCheckConstraint("ck_lines_payslip_and_kind_together", "(payslip_id IS NULL) = (payslip_kind IS NULL)");
            table.HasCheckConstraint(
                "ck_lines_percentage_range", "percentage_rate IS NULL OR (percentage_rate >= 0 AND percentage_rate <= 100)");

            // A percentage follows a line or a payslip's gross, never both and never neither
            table.HasCheckConstraint(
                "ck_lines_percentage_base",
                "(percentage_rate IS NULL AND percentage_base_line_id IS NULL AND percentage_base_payslip_id IS NULL) "
                + "OR (percentage_rate IS NOT NULL AND (percentage_base_line_id IS NULL) <> (percentage_base_payslip_id IS NULL))");
        });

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

        builder.Property(line => line.TakesPayments)
            .HasDefaultValue(true)
            .IsRequired();

        builder.Property(line => line.IsTaxed)
            .HasDefaultValue(true)
            .IsRequired();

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

        // A payslip line carries its payslip and its kind together; the budget keeps that rule. Net pay is no payslip line
        builder.Property(line => line.PayslipId)
            .IsRequired(false);

        builder.HasOne<Payslip>()
            .WithMany()
            .HasForeignKey(line => line.PayslipId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.Property(line => line.PayslipKind)
            .HasConversion<string>()
            .HasMaxLength(EnumColumnLength)
            .IsRequired(false);

        // A percentage line plans a rate, 0 to 100 with four decimals, of what its base plans: another line of the budget,
        // or a payslip's gross. The budget keeps the rule that a base can't be removed while a line follows it
        builder.Property(line => line.PercentageRate)
            .HasPrecision(PercentPrecision, PercentScale)
            .IsRequired(false);

        builder.Property(line => line.PercentageBaseLineId)
            .IsRequired(false);

        builder.HasOne<Line>()
            .WithMany()
            .HasForeignKey(line => line.PercentageBaseLineId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.Property(line => line.PercentageBasePayslipId)
            .IsRequired(false);

        builder.HasOne<Payslip>()
            .WithMany()
            .HasForeignKey(line => line.PercentageBasePayslipId)
            .OnDelete(DeleteBehavior.NoAction);

        // Year copy raises a line that follows inflation; no line does until it is chosen
        builder.Property(line => line.FollowsInflation)
            .HasDefaultValue(false)
            .IsRequired();

        // A line copied from last year's budget points at the line it came from, so it can be followed across years.
        // That line may go later; the copy stays, and only forgets where it came from
        builder.Property(line => line.CopiedFromLineId)
            .IsRequired(false);

        builder.HasOne<Line>()
            .WithMany()
            .HasForeignKey(line => line.CopiedFromLineId)
            .OnDelete(DeleteBehavior.SetNull);

        // The payers belong to the line and are always loaded with it
        builder.OwnsMany(line => line.Payers, payers =>
        {
            payers.ToTable("line_payers", "budget");
            payers.WithOwner().HasForeignKey("LineId");
            payers.HasKey("LineId", nameof(Payer.UserId)).HasName("pk_line_payers");

            payers.Property(payer => payer.UserId)
                .IsRequired();

            payers.Property(payer => payer.Percent)
                .IsRequired();

            payers.HasOne<User>()
                .WithMany()
                .HasForeignKey(payer => payer.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // A change of who pays holds one row per payer from a month; the rows of one month are that month's split
        builder.OwnsMany(line => line.PayerChanges, changes =>
        {
            changes.ToTable("line_payer_changes", "budget", table =>
                table.HasCheckConstraint("ck_line_payer_changes_percent", "percent >= 1 AND percent <= 100"));
            changes.WithOwner().HasForeignKey("LineId");
            changes.HasKey("LineId", nameof(PayerChange.FromMonth), nameof(PayerChange.UserId)).HasName("pk_line_payer_changes");
            changes.Property(change => change.FromMonth).ValueGeneratedNever();
            changes.Property(change => change.UserId).ValueGeneratedNever();
            changes.Property(change => change.Percent).IsRequired();
            changes.HasOne<User>().WithMany().HasForeignKey(change => change.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        // The dated changes, the overrides and the planned amounts worked out from them belong to the line and are always loaded with it
        builder.OwnsMany(line => line.Changes, changes =>
        {
            changes.ToTable("line_changes", "budget");
            changes.WithOwner().HasForeignKey("LineId");
            changes.HasKey("LineId", nameof(DatedChange.Month));
            changes.Property(change => change.Month).ValueGeneratedNever();
            changes.Property(change => change.Amount).HasRandAmount();
            changes.OwnsOne(change => change.Rise, ConfigureRise);
        });

        // A rental share is the part of an expense line that a rental unit carries from a month; a unit can't be removed while it shares a line
        builder.OwnsMany(line => line.RentalShares, share =>
        {
            share.ToTable("line_rental_shares", "budget", table =>
                table.HasCheckConstraint("ck_line_rental_shares_percent", "percent >= 0 AND percent <= 100"));
            share.WithOwner().HasForeignKey("LineId");
            share.HasKey("LineId", nameof(RentalShare.RentalUnitId), nameof(RentalShare.FromMonth));
            share.Property(item => item.RentalUnitId).ValueGeneratedNever();
            share.Property(item => item.FromMonth).ValueGeneratedNever();
            share.HasOne<RentalUnit>().WithMany().HasForeignKey(item => item.RentalUnitId).OnDelete(DeleteBehavior.NoAction);
            share.Property(item => item.Percent).HasPrecision(PercentPrecision, PercentScale).IsRequired();
        });

        // A yearly change raises or lowers the baseline from a month, by a percentage or an amount (never both), and keeps its rate
        builder.OwnsMany(line => line.YearlyChanges, yearly =>
        {
            yearly.ToTable("line_yearly_changes", "budget", table =>
                table.HasCheckConstraint("ck_line_yearly_changes_percent_or_amount", "(percent IS NULL) <> (amount IS NULL)"));
            yearly.WithOwner().HasForeignKey("LineId");
            yearly.HasKey(change => change.Id);
            yearly.Property(change => change.Id).ValueGeneratedNever();
            yearly.Property(change => change.FromMonth).IsRequired();
            yearly.Property(change => change.Percent).HasPrecision(PercentPrecision, PercentScale).IsRequired(false);
            yearly.Property(change => change.Amount).HasRandAmount().IsRequired(false);
        });

        // A conditional change does the same from a trigger's month; its trigger can't be removed while it follows it
        builder.OwnsMany(line => line.ConditionalChanges, conditional =>
        {
            conditional.ToTable("line_conditional_changes", "budget", table =>
                table.HasCheckConstraint("ck_line_conditional_changes_percent_or_amount", "(percent IS NULL) <> (amount IS NULL)"));
            conditional.WithOwner().HasForeignKey("LineId");
            conditional.HasKey(change => change.Id);
            conditional.Property(change => change.Id).ValueGeneratedNever();
            conditional.Property(change => change.TriggerId).IsRequired();
            conditional.HasOne<Trigger>().WithMany().HasForeignKey(change => change.TriggerId).OnDelete(DeleteBehavior.NoAction);
            conditional.Property(change => change.Percent).HasPrecision(PercentPrecision, PercentScale).IsRequired(false);
            conditional.Property(change => change.Amount).HasRandAmount().IsRequired(false);
        });

        // A triggered who-pays change holds one row per payer; the rows of one change are its whole split, which starts in
        // its trigger's month. Its trigger can't be removed while it follows it
        builder.OwnsMany(line => line.TriggeredPayers, payers =>
        {
            payers.ToTable("line_triggered_payer_changes", "budget", table =>
                table.HasCheckConstraint("ck_line_triggered_payer_changes_percent", "percent >= 1 AND percent <= 100"));
            payers.WithOwner().HasForeignKey("LineId");
            payers.HasKey("LineId", nameof(TriggeredPayer.ChangeId), nameof(TriggeredPayer.UserId)).HasName("pk_line_triggered_payer_changes");
            payers.Property(payer => payer.ChangeId).ValueGeneratedNever();
            payers.Property(payer => payer.UserId).ValueGeneratedNever();
            payers.Property(payer => payer.TriggerId).IsRequired();
            payers.Property(payer => payer.Percent).IsRequired();
            payers.Property(payer => payer.Sequence).IsRequired();
            payers.HasOne<Trigger>().WithMany().HasForeignKey(payer => payer.TriggerId).OnDelete(DeleteBehavior.NoAction);
            payers.HasOne<User>().WithMany().HasForeignKey(payer => payer.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        // A triggered rental share is a rental unit's share of an expense line from its trigger's month
        builder.OwnsMany(line => line.TriggeredRentalShares, share =>
        {
            share.ToTable("line_triggered_rental_shares", "budget", table =>
                table.HasCheckConstraint("ck_line_triggered_rental_shares_percent", "percent >= 0 AND percent <= 100"));
            share.WithOwner().HasForeignKey("LineId");
            share.HasKey(item => item.Id);
            share.Property(item => item.Id).ValueGeneratedNever();
            share.Property(item => item.TriggerId).IsRequired();
            share.Property(item => item.RentalUnitId).IsRequired();
            share.Property(item => item.Percent).HasPrecision(PercentPrecision, PercentScale).IsRequired();
            share.Property(item => item.Sequence).IsRequired();
            share.HasOne<Trigger>().WithMany().HasForeignKey(item => item.TriggerId).OnDelete(DeleteBehavior.NoAction);
            share.HasOne<RentalUnit>().WithMany().HasForeignKey(item => item.RentalUnitId).OnDelete(DeleteBehavior.NoAction);
        });

        // What each trigger folded in at year copy did on the line, so the folding can be undone exactly. It goes with its
        // folded trigger. Every part of it belongs to the effect and is always loaded with it
        builder.OwnsMany(line => line.FoldedEffects, effect =>
        {
            effect.ToTable("line_folded_effects", "budget");
            effect.WithOwner().HasForeignKey("LineId");
            effect.HasKey("LineId", nameof(FoldedLineEffect.FoldedTriggerId)).HasName("pk_line_folded_effects");
            effect.Property(item => item.FoldedTriggerId).ValueGeneratedNever();
            effect.HasOne<FoldedTrigger>().WithMany().HasForeignKey(item => item.FoldedTriggerId).OnDelete(DeleteBehavior.Cascade);

            effect.OwnsMany(item => item.ConditionalChanges, changes =>
            {
                changes.ToTable("line_folded_effect_changes", "budget", table =>
                    table.HasCheckConstraint("ck_line_folded_effect_changes_percent_or_amount", "(percent IS NULL) <> (amount IS NULL)"));
                changes.WithOwner().HasForeignKey("LineId", nameof(FoldedLineEffect.FoldedTriggerId));
                changes.HasKey("LineId", nameof(FoldedLineEffect.FoldedTriggerId), nameof(FoldedConditionalChange.Position)).HasName("pk_line_folded_effect_changes");
                changes.Property(change => change.Position).ValueGeneratedNever();
                changes.Property(change => change.Percent).HasPrecision(PercentPrecision, PercentScale).IsRequired(false);
                changes.Property(change => change.Amount).HasRandAmount().IsRequired(false);
            });

            effect.OwnsMany(item => item.Payers, payers =>
            {
                payers.ToTable("line_folded_effect_payers", "budget", table =>
                    table.HasCheckConstraint("ck_line_folded_effect_payers_percent", "percent >= 1 AND percent <= 100"));
                payers.WithOwner().HasForeignKey("LineId", nameof(FoldedLineEffect.FoldedTriggerId));
                payers.HasKey("LineId", nameof(FoldedLineEffect.FoldedTriggerId), nameof(FoldedPayer.Sequence), nameof(FoldedPayer.UserId)).HasName("pk_line_folded_effect_payers");
                payers.Property(payer => payer.Sequence).ValueGeneratedNever();
                payers.Property(payer => payer.UserId).ValueGeneratedNever();
                payers.Property(payer => payer.Percent).IsRequired();
                payers.HasOne<User>().WithMany().HasForeignKey(payer => payer.UserId).OnDelete(DeleteBehavior.Restrict);
            });

            effect.OwnsMany(item => item.RentalShares, shares =>
            {
                shares.ToTable("line_folded_effect_shares", "budget", table =>
                    table.HasCheckConstraint("ck_line_folded_effect_shares_percent", "percent >= 0 AND percent <= 100"));
                shares.WithOwner().HasForeignKey("LineId", nameof(FoldedLineEffect.FoldedTriggerId));
                shares.HasKey("LineId", nameof(FoldedLineEffect.FoldedTriggerId), nameof(FoldedRentalShare.Sequence)).HasName("pk_line_folded_effect_shares");
                shares.Property(share => share.Sequence).ValueGeneratedNever();
                shares.Property(share => share.RentalUnitId).IsRequired();
                shares.Property(share => share.Percent).HasPrecision(PercentPrecision, PercentScale).IsRequired();
                shares.HasOne<RentalUnit>().WithMany().HasForeignKey(share => share.RentalUnitId).OnDelete(DeleteBehavior.NoAction);
            });

            effect.Ignore(item => item.PayerChanges);
        });

        // What the line started from with and without the folded triggers, for a line one of them touched
        builder.OwnsOne(line => line.FoldedBase, folded =>
        {
            folded.ToTable("line_folded_bases", "budget");
            // One for a line, so the line's ID is its key: the table calls the column id, as EF does for an owned single
            folded.WithOwner().HasForeignKey("LineId");
            folded.HasKey("LineId").HasName("pk_line_folded_bases");
            folded.Property(item => item.UnfoldedBaseline).HasRandAmount().IsRequired(false);
            folded.Property(item => item.FoldedBaseline).HasRandAmount().IsRequired(false);
            folded.Property(item => item.FollowedInflation).HasDefaultValue(false).IsRequired();

            folded.OwnsMany(item => item.Payers, payers =>
            {
                payers.ToTable("line_folded_base_payers", "budget", table =>
                    table.HasCheckConstraint("ck_line_folded_base_payers_percent", "percent >= 1 AND percent <= 100"));
                payers.WithOwner().HasForeignKey("LineId");
                payers.HasKey("LineId", nameof(FoldedBasePayer.Folded), nameof(FoldedBasePayer.UserId)).HasName("pk_line_folded_base_payers");
                payers.Property(payer => payer.Folded).ValueGeneratedNever();
                payers.Property(payer => payer.UserId).ValueGeneratedNever();
                payers.Property(payer => payer.Percent).IsRequired();
                payers.HasOne<User>().WithMany().HasForeignKey(payer => payer.UserId).OnDelete(DeleteBehavior.Restrict);
            });

            folded.OwnsMany(item => item.RentalShares, shares =>
            {
                shares.ToTable("line_folded_base_shares", "budget", table =>
                {
                    table.HasCheckConstraint("ck_line_folded_base_shares_unfolded_percent", "unfolded_percent >= 0 AND unfolded_percent <= 100");
                    table.HasCheckConstraint("ck_line_folded_base_shares_folded_percent", "folded_percent >= 0 AND folded_percent <= 100");
                });
                shares.WithOwner().HasForeignKey("LineId");
                shares.HasKey("LineId", nameof(FoldedBaseShare.RentalUnitId)).HasName("pk_line_folded_base_shares");
                shares.Property(share => share.RentalUnitId).ValueGeneratedNever();
                shares.Property(share => share.UnfoldedPercent).HasPrecision(PercentPrecision, PercentScale).IsRequired();
                shares.Property(share => share.FoldedPercent).HasPrecision(PercentPrecision, PercentScale).IsRequired();
                shares.HasOne<RentalUnit>().WithMany().HasForeignKey(share => share.RentalUnitId).OnDelete(DeleteBehavior.NoAction);
            });

            folded.Ignore(item => item.UnfoldedPayers);
            folded.Ignore(item => item.FoldedPayers);
            folded.Ignore(item => item.UnfoldedRentalShares);
            folded.Ignore(item => item.FoldedRentalShares);
        });

        // Who paid in a month before the current one, kept as planned when a trigger or its effects changed
        builder.OwnsMany(line => line.KeptPayers, kept =>
        {
            kept.ToTable("line_kept_payers", "budget", table =>
                table.HasCheckConstraint("ck_line_kept_payers_percent", "percent >= 1 AND percent <= 100"));
            kept.WithOwner().HasForeignKey("LineId");
            kept.HasKey("LineId", nameof(KeptPayer.Month), nameof(KeptPayer.UserId)).HasName("pk_line_kept_payers");
            kept.Property(item => item.Month).ValueGeneratedNever();
            kept.Property(item => item.UserId).ValueGeneratedNever();
            kept.Property(item => item.Percent).IsRequired();
            kept.HasOne<User>().WithMany().HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        // A rental unit's share in a month before the current one, kept as planned
        builder.OwnsMany(line => line.KeptRentalShares, kept =>
        {
            kept.ToTable("line_kept_rental_shares", "budget", table =>
                table.HasCheckConstraint("ck_line_kept_rental_shares_percent", "percent >= 0 AND percent <= 100"));
            kept.WithOwner().HasForeignKey("LineId");
            kept.HasKey("LineId", nameof(KeptRentalShare.RentalUnitId), nameof(KeptRentalShare.Month)).HasName("pk_line_kept_rental_shares");
            kept.Property(item => item.RentalUnitId).ValueGeneratedNever();
            kept.Property(item => item.Month).ValueGeneratedNever();
            kept.Property(item => item.Percent).HasPrecision(PercentPrecision, PercentScale).IsRequired();
            kept.HasOne<RentalUnit>().WithMany().HasForeignKey(item => item.RentalUnitId).OnDelete(DeleteBehavior.NoAction);
        });

        // A seasonal variation raises or lowers the amount in its chosen months only, by a percentage or an amount (never both)
        builder.OwnsMany(line => line.SeasonalVariations, seasonal =>
        {
            seasonal.ToTable("line_seasonal_variations", "budget", table =>
            {
                table.HasCheckConstraint("ck_line_seasonal_variations_percent_or_amount", "(percent IS NULL) <> (amount IS NULL)");
                table.HasCheckConstraint("ck_line_seasonal_variations_has_months", "cardinality(months) > 0");
            });
            seasonal.WithOwner().HasForeignKey("LineId");
            seasonal.HasKey(variation => variation.Id);
            seasonal.Property(variation => variation.Id).ValueGeneratedNever();
            seasonal.Property(variation => variation.Months).HasField("_months").IsRequired();
            seasonal.Property(variation => variation.AppliesFromMonth).IsRequired();
            seasonal.Property(variation => variation.Percent).HasPrecision(PercentPrecision, PercentScale).IsRequired(false);
            seasonal.Property(variation => variation.Amount).HasRandAmount().IsRequired(false);
        });

        builder.OwnsMany(line => line.PlannedAmounts, planned =>
        {
            planned.ToTable("line_planned_amounts", "budget");
            planned.WithOwner().HasForeignKey("LineId");
            planned.HasKey("LineId", nameof(PlannedAmount.Month));
            planned.Property(amount => amount.Month).ValueGeneratedNever();
            planned.Property(amount => amount.Amount).HasRandAmount();
            planned.Property(amount => amount.CalculatedAmount).HasRandAmount();
        });

        // An override replaces one month's planned amount and is kept across recalculations
        builder.OwnsMany(line => line.Overrides, overrides =>
        {
            overrides.ToTable("line_overrides", "budget");
            overrides.WithOwner().HasForeignKey("LineId");
            overrides.HasKey("LineId", nameof(Override.Month));
            overrides.Property(o => o.Month).ValueGeneratedNever();
            overrides.Property(o => o.Amount).HasRandAmount();
        });

        // An event line's amount in one chosen month; every other month plans R0
        builder.OwnsMany(line => line.EventAmounts, eventAmounts =>
        {
            eventAmounts.ToTable("line_event_amounts", "budget");
            eventAmounts.WithOwner().HasForeignKey("LineId");
            eventAmounts.HasKey("LineId", nameof(EventAmount.Month));
            eventAmounts.Property(e => e.Month).ValueGeneratedNever();
            eventAmounts.Property(e => e.Amount).HasRandAmount();
            eventAmounts.OwnsOne(e => e.Rise, ConfigureRise);
        });

        builder.HasAuditInfo(line => line.AuditInfo);

        builder.Ignore(line => line.Beneficiary);
        builder.Ignore(line => line.TriggeredPayerChanges);
        builder.Ignore(line => line.HasRentalShares);
    }

    // How year copy raised an amount, in the amount's own row. The amount before the rise is there when there is one,
    // while the percentage is missing when there was no figure
    private static void ConfigureRise<TAmount>(OwnedNavigationBuilder<TAmount, InflationRise> rise)
        where TAmount : class
    {
        rise.Property(item => item.Percent).HasPrecision(PercentPrecision, PercentScale).IsRequired(false);
        rise.Property(item => item.From).HasRandAmount().IsRequired();
        rise.Ignore(item => item.Raised);
    }
}
