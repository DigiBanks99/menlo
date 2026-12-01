using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Common.ValueConverters;

internal sealed class SeasonalVariationIdValueConverter()
    : ValueConverter<SeasonalVariationId, Guid>(id => id.Value, guid => new SeasonalVariationId(guid));
