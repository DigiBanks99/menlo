using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Common.ValueConverters;

internal sealed class PaymentIdValueConverter()
    : ValueConverter<PaymentId, Guid>(id => id.Value, guid => new PaymentId(guid));
