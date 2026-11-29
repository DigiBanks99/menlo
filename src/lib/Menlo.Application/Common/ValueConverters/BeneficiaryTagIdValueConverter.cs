using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Common.ValueConverters;

internal sealed class BeneficiaryTagIdValueConverter()
    : ValueConverter<BeneficiaryTagId, Guid>(id => id.Value, guid => new BeneficiaryTagId(guid));
