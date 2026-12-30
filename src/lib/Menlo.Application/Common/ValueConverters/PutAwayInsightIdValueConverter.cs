using Menlo.Lib.Insights.ValueObjects;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Common.ValueConverters;

internal sealed class PutAwayInsightIdValueConverter()
    : ValueConverter<PutAwayInsightId, Guid>(id => id.Value, guid => new PutAwayInsightId(guid));
