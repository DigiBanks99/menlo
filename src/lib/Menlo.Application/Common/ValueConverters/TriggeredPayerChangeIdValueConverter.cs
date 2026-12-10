using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Common.ValueConverters;

internal sealed class TriggeredPayerChangeIdValueConverter()
    : ValueConverter<TriggeredPayerChangeId, Guid>(id => id.Value, guid => new TriggeredPayerChangeId(guid));
