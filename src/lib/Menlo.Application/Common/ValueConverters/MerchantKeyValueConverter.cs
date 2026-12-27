using Menlo.Lib.Statements.ValueObjects;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Common.ValueConverters;

internal sealed class MerchantKeyValueConverter()
    : ValueConverter<MerchantKey, string>(key => key.Value, value => MerchantKey.FromStored(value));
