using Menlo.Lib.Common.ValueObjects;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Menlo.Application.Common.ValueConverters;

internal static class RandMoneyPropertyBuilderExtensions
{
    private const int AmountPrecision = 18;
    private const int AmountScale = 2;

    /// <summary>
    /// Maps a <see cref="Money"/> property as a rand amount in a <c>numeric(18,2)</c> column.
    /// </summary>
    public static PropertyBuilder<Money> HasRandAmount(this PropertyBuilder<Money> property) =>
        property
            .HasConversion<RandMoneyValueConverter>()
            .HasPrecision(AmountPrecision, AmountScale);

    /// <inheritdoc cref="HasRandAmount(PropertyBuilder{Money})"/>
    public static PropertyBuilder<Money?> HasRandAmount(this PropertyBuilder<Money?> property) =>
        property
            .HasConversion<RandMoneyValueConverter>()
            .HasPrecision(AmountPrecision, AmountScale);
}
