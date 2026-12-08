using Menlo.Application.Common.ValueConverters;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Budget.EntityConfigurations;

public sealed class DroppedSuggestionEntityTypeConfiguration : IEntityTypeConfiguration<DroppedSuggestion>
{
    private const int EnumColumnLength = 20;

    public void Configure(EntityTypeBuilder<DroppedSuggestion> builder)
    {
        builder.ToTable("dropped_suggestions", "budget");

        // One memory for each line and trigger of a budget; dropping it again updates how the line was doing
        builder.HasKey(dropped => new { dropped.BudgetId, dropped.LineId, dropped.Trigger });

        // The line has no foreign key: the budget forgets a line's suggestions when it removes the line
        builder.Property(dropped => dropped.Trigger)
            .HasConversion<string>()
            .HasMaxLength(EnumColumnLength);

        builder.Property(dropped => dropped.Band)
            .HasConversion<VarianceBandValueConverter>()
            .HasMaxLength(EnumColumnLength)
            .IsRequired();
    }
}
