using Menlo.Lib.Purchases.ValueObjects;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Common.ValueConverters;

internal sealed class ProductIdValueConverter()
    : ValueConverter<ProductId, Guid>(id => id.Value, guid => new ProductId(guid));
