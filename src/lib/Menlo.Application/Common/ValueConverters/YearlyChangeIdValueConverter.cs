using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Common.ValueConverters;

internal sealed class YearlyChangeIdValueConverter()
    : ValueConverter<YearlyChangeId, Guid>(id => id.Value, guid => new YearlyChangeId(guid));
