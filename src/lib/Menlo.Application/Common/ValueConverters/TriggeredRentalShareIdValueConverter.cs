using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Common.ValueConverters;

internal sealed class TriggeredRentalShareIdValueConverter()
    : ValueConverter<TriggeredRentalShareId, Guid>(id => id.Value, guid => new TriggeredRentalShareId(guid));
