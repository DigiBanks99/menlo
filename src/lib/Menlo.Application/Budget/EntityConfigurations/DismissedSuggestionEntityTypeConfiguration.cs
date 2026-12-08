using Menlo.Application.Common.ValueConverters;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Budget.EntityConfigurations;

public sealed class DismissedSuggestionEntityTypeConfiguration : IEntityTypeConfiguration<DismissedSuggestion>
{
    private const int EnumColumnLength = 20;

    // Amounts are rand, so only the decimal is stored
    private static readonly ValueConverter<Money, decimal> MoneyConverter = new(
        money => money.Amount,
        amount => Money.Create(amount, PlanCalculator.Currency).Value);

    public void Configure(EntityTypeBuilder<DismissedSuggestion> builder)
    {
        builder.ToTable("dismissed_suggestions", "budget");

        // One memory for each line and trigger of a budget; dismissing it again updates how the line was doing
        builder.HasKey(dismissed => new { dismissed.BudgetId, dismissed.LineId, dismissed.Trigger });

        // The line has no foreign key: the budget forgets a line's suggestions when it removes the line
        builder.Property(dismissed => dismissed.Trigger)
            .HasConversion<string>()
            .HasMaxLength(EnumColumnLength);

        builder.Property(dismissed => dismissed.NetMemberId)
            .IsRequired(false);

        builder.Property(dismissed => dismissed.NetLowestPlanned)
            .HasConversion(MoneyConverter)
            .HasPrecision(18, 2)
            .IsRequired(false);

        builder.Ignore(dismissed => dismissed.Net);

        builder.Property(dismissed => dismissed.Band)
            .HasConversion<VarianceBandValueConverter>()
            .HasMaxLength(EnumColumnLength)
            .IsRequired();
    }
}
