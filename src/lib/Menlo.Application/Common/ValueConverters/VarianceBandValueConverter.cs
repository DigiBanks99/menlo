using Menlo.Lib.Budget;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Menlo.Application.Common.ValueConverters;

/// <summary>
/// Stores a <see cref="VarianceBand"/> as its name, such as <c>OnPlan</c>, the same string the enum it replaced stored.
/// </summary>
internal sealed class VarianceBandValueConverter()
    : ValueConverter<VarianceBand, string>(band => band.Name, name => VarianceBand.Parse(name));
