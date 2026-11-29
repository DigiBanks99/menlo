using Menlo.Lib.Common.ValueObjects;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Common.ValueConverters;

/// <summary>
/// Stores a rand amount as a bare decimal. Payments are in rands only, so no currency column is kept.
/// </summary>
internal sealed class RandMoneyValueConverter()
    : ValueConverter<Money, decimal>(money => money.Amount, amount => Money.Create(amount, "ZAR").Value);
