using Menlo.Lib.Purchases.ValueObjects;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Common.ValueConverters;

internal sealed class SpellingTextValueConverter()
    : ValueConverter<SpellingText, string>(text => text.Value, value => SpellingText.FromStored(value));
