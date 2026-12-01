using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Common.ValueConverters;

internal sealed class TriggerIdValueConverter()
    : ValueConverter<TriggerId, Guid>(id => id.Value, guid => new TriggerId(guid));
