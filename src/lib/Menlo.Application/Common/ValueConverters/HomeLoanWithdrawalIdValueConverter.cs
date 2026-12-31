using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Common.ValueConverters;

internal sealed class HomeLoanWithdrawalIdValueConverter()
    : ValueConverter<HomeLoanWithdrawalId, Guid>(id => id.Value, guid => new HomeLoanWithdrawalId(guid));
