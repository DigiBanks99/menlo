using Menlo.Lib.Purchases.ValueObjects;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Common.ValueConverters;

internal sealed class ProductGroupIdValueConverter()
    : ValueConverter<ProductGroupId, Guid>(id => id.Value, guid => new ProductGroupId(guid));
