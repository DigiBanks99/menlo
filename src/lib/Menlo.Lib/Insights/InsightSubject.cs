using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Statements.ValueObjects;

namespace Menlo.Lib.Insights;

/// <summary>
/// A merchant the household pays without a line for it.
/// </summary>
/// <param name="Key">What tells it from other merchants.</param>
/// <param name="Name">What its most recent payment calls it.</param>
/// <param name="CategoryId">The category that payment is on.</param>
public sealed record Merchant(MerchantKey Key, string Name, CategoryId CategoryId);

/// <summary>
/// Everything a member receives.
/// </summary>
/// <param name="Member">The member.</param>
/// <param name="Name">Their name.</param>
public sealed record MemberIncome(UserId Member, string Name);

/// <summary>
/// Everything the household pays.
/// </summary>
public sealed record AllCosts;

/// <summary>
/// What a finding is about.
/// </summary>
public union InsightSubject(HistoryLine, HistoryCategory, Merchant, MemberIncome, AllCosts)
{
    /// <summary>Gets what to call it.</summary>
    public string Name => this switch
    {
        HistoryLine line => line.Name,
        HistoryCategory category => category.Name,
        Merchant merchant => merchant.Name,
        MemberIncome income => income.Name,
        AllCosts => "All costs"
    };

    /// <summary>Gets the category it belongs to, or <see langword="null"/> when it is about more than one.</summary>
    public CategoryId? CategoryId => this switch
    {
        HistoryLine line => line.CategoryId,
        HistoryCategory category => category.Id,
        Merchant merchant => merchant.CategoryId,
        MemberIncome => null,
        AllCosts => null
    };
}
