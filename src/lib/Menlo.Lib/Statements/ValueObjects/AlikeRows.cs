using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Statements.Enums;

namespace Menlo.Lib.Statements.ValueObjects;

/// <summary>
/// What rows of one account have in common when they could be the same transaction. Two equal fares on one day are alike
/// and both real, so alike rows are counted, never just looked up.
/// </summary>
/// <param name="Date">The date.</param>
/// <param name="Direction">Which way the money went.</param>
/// <param name="Amount">The amount.</param>
/// <param name="Merchant">The merchant.</param>
public sealed record AlikeRows(DateOnly Date, StatementDirection Direction, Money Amount, MerchantKey Merchant);
