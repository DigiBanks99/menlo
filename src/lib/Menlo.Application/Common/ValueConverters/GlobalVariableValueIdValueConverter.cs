using Menlo.Lib.GlobalVariables.ValueObjects;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Common.ValueConverters;

internal sealed class GlobalVariableValueIdValueConverter()
    : ValueConverter<GlobalVariableValueId, Guid>(id => id.Value, guid => new GlobalVariableValueId(guid));
