using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Common.ValueConverters;

internal sealed class HomeLoanIdValueConverter()
    : ValueConverter<HomeLoanId, Guid>(id => id.Value, guid => new HomeLoanId(guid));
