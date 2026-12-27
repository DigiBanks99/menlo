using Menlo.Lib.Statements.ValueObjects;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Common.ValueConverters;

internal sealed class StatementIdValueConverter()
    : ValueConverter<StatementId, Guid>(id => id.Value, guid => new StatementId(guid));
