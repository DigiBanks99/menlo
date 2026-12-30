using Menlo.Lib.Purchases.ValueObjects;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Common.ValueConverters;

internal sealed class SpellingIdValueConverter()
    : ValueConverter<SpellingId, Guid>(id => id.Value, guid => new SpellingId(guid));
