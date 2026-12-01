using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Common.ValueConverters;

internal sealed class ConditionalChangeIdValueConverter()
    : ValueConverter<ConditionalChangeId, Guid>(id => id.Value, guid => new ConditionalChangeId(guid));
