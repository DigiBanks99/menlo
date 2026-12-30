using Menlo.Lib.Purchases.ValueObjects;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Common.ValueConverters;

internal sealed class PurchaseIdValueConverter()
    : ValueConverter<PurchaseId, Guid>(id => id.Value, guid => new PurchaseId(guid));
