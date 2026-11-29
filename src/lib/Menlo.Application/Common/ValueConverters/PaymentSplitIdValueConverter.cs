using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Common.ValueConverters;

internal sealed class PaymentSplitIdValueConverter()
    : ValueConverter<PaymentSplitId, Guid>(id => id.Value, guid => new PaymentSplitId(guid));
