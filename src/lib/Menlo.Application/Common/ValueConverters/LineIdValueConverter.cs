using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Common.ValueConverters;

internal sealed class LineIdValueConverter()
    : ValueConverter<LineId, Guid>(id => id.Value, guid => new LineId(guid));
