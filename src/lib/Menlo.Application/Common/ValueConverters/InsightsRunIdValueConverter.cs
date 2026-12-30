using Menlo.Lib.Insights.ValueObjects;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Common.ValueConverters;

internal sealed class InsightsRunIdValueConverter()
    : ValueConverter<InsightsRunId, Guid>(id => id.Value, guid => new InsightsRunId(guid));
