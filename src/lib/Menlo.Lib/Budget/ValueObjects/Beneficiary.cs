using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// Who a budget line is for: a household member, the household as a whole, or a named beneficiary tag for someone who
/// doesn't sign in. It is a tag on the line, not a level of grouping.
/// </summary>
public sealed record Beneficiary
{
    private Beneficiary(BeneficiaryKind kind, UserId? memberId, BeneficiaryTagId? tagId)
    {
        Kind = kind;
        MemberId = memberId;
        TagId = tagId;
    }

    /// <summary>Gets the kind of beneficiary.</summary>
    public BeneficiaryKind Kind { get; }

    /// <summary>Gets the member, for a <see cref="BeneficiaryKind.Member"/>; otherwise <see langword="null"/>.</summary>
    public UserId? MemberId { get; }

    /// <summary>Gets the tag, for a <see cref="BeneficiaryKind.Tag"/>; otherwise <see langword="null"/>.</summary>
    public BeneficiaryTagId? TagId { get; }

    /// <summary>Gets the household as a whole.</summary>
    public static Beneficiary Household { get; } = new(BeneficiaryKind.Household, null, null);

    /// <summary>A line for a household member.</summary>
    public static Beneficiary ForMember(UserId memberId) => new(BeneficiaryKind.Member, memberId, null);

    /// <summary>A line for someone a beneficiary tag names.</summary>
    public static Beneficiary ForTag(BeneficiaryTagId tagId) => new(BeneficiaryKind.Tag, null, tagId);

    /// <summary>
    /// Picks a beneficiary from the three ways to name one, of which exactly one must be given.
    /// </summary>
    /// <param name="memberId">The member, if the line is for one.</param>
    /// <param name="tagId">The tag, if the line is for someone a tag names.</param>
    /// <param name="household">Whether the line is for the household as a whole.</param>
    /// <returns>The beneficiary, or why it can't be one: none or more than one was given.</returns>
    public static Result<Beneficiary, BudgetError> Choose(UserId? memberId, BeneficiaryTagId? tagId, bool household)
    {
        int given = (memberId is null ? 0 : 1) + (tagId is null ? 0 : 1) + (household ? 1 : 0);
        if (given != 1)
        {
            return new InvalidBeneficiaryError();
        }

        if (memberId is { } member)
        {
            return ForMember(member);
        }

        return tagId is { } tag ? ForTag(tag) : Household;
    }

    /// <summary>
    /// Rebuilds a beneficiary from how it is stored.
    /// </summary>
    internal static Beneficiary From(BeneficiaryKind kind, UserId? memberId, BeneficiaryTagId? tagId) =>
        new(kind, memberId, tagId);
}

/// <summary>
/// The kinds of beneficiary a budget line can have.
/// </summary>
public enum BeneficiaryKind
{
    /// <summary>A household member.</summary>
    Member = 1,

    /// <summary>The household as a whole.</summary>
    Household = 2,

    /// <summary>Someone a beneficiary tag names, who doesn't sign in.</summary>
    Tag = 3
}
