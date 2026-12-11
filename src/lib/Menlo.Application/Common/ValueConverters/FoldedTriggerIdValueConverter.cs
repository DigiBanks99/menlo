using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Common.ValueConverters;

internal sealed class FoldedTriggerIdValueConverter()
    : ValueConverter<FoldedTriggerId, Guid>(id => id.Value, guid => new FoldedTriggerId(guid));
