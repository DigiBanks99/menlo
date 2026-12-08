using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Enums;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// A named tag for someone a budget line is for who doesn't sign in, such as a child. It is typed once and reused by
/// lines in every budget. Renaming it is an edit that keeps its identity, so every line that uses it follows.
/// </summary>
public sealed class BeneficiaryTag : IAggregateRoot<BeneficiaryTagId>, IAuditable
{
    /// <summary>The longest name a beneficiary tag can have.</summary>
    public const int MaxNameLength = 100;

    /// <summary>
    /// Private constructor for EF Core hydration.
    /// </summary>
    private BeneficiaryTag(
        BeneficiaryTagId id,
        string name)
    {
        Id = id;
        Name = name;
    }

    /// <summary>
    /// Gets the unique identifier for this tag.
    /// </summary>
    public BeneficiaryTagId Id { get; }

    /// <summary>
    /// Gets the tag's name, a label such as a child's first name. It is unique among tags, ignoring case; where tags
    /// are stored checks that, since one tag can't see the others.
    /// </summary>
    public string Name { get; private set; }

    private AuditInfo _audit;

    /// <summary>
    /// Who created and last modified this, and when. The <see cref="IAuditable"/> members read from it.
    /// </summary>
    public AuditInfo AuditInfo => _audit;

    /// <inheritdoc />
    public UserId? CreatedBy => _audit.CreatedBy;

    /// <inheritdoc />
    public DateTimeOffset? CreatedAt => _audit.CreatedAt;

    /// <inheritdoc />
    public UserId? ModifiedBy => _audit.ModifiedBy;

    /// <inheritdoc />
    public DateTimeOffset? ModifiedAt => _audit.ModifiedAt;

    /// <summary>
    /// Makes a beneficiary tag.
    /// </summary>
    /// <param name="name">The tag's name. Spaces around it are trimmed.</param>
    /// <returns>The new tag, or why it can't be made: its name is blank or too long.</returns>
    public static Result<BeneficiaryTag, BudgetError> Create(string? name)
    {
        if (!TextRule.TryTrim(name, MaxNameLength, out string? trimmed))
        {
            return new InvalidBeneficiaryTagNameError(name);
        }

        return new BeneficiaryTag(
            id: BeneficiaryTagId.NewId(),
            name: trimmed);
    }

    /// <summary>
    /// Renames the tag. Its identity stays, so every line that uses it follows.
    /// </summary>
    /// <param name="name">The new name. Spaces around it are trimmed.</param>
    /// <returns>Success, or why it can't be renamed: the name is blank or too long.</returns>
    public UnitResult<BudgetError> Rename(string? name)
    {
        if (!TextRule.TryTrim(name, MaxNameLength, out string? trimmed))
        {
            return UnitResult.Failure<BudgetError>(new InvalidBeneficiaryTagNameError(name));
        }

        Name = trimmed;
        return UnitResult.Success<BudgetError>();
    }

    /// <inheritdoc />
    public void Audit(IAuditStampFactory factory, AuditOperation operation) =>
        _audit = _audit.Apply(factory.CreateStamp(), operation);
}
