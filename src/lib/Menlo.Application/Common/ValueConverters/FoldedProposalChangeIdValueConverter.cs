using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Common.ValueConverters;

internal sealed class FoldedProposalChangeIdValueConverter()
    : ValueConverter<FoldedProposalChangeId, Guid>(id => id.Value, guid => new FoldedProposalChangeId(guid));
