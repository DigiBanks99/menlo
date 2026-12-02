using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Common.ValueConverters;

internal sealed class ProposalChangeIdValueConverter()
    : ValueConverter<ProposalChangeId, Guid>(id => id.Value, guid => new ProposalChangeId(guid));
