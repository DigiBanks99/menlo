using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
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
        string name,
        UserId? createdBy,
        DateTimeOffset? createdAt,
        UserId? modifiedBy,
        DateTimeOffset? modifiedAt)
    {
        Id = id;
        Name = name;
        CreatedBy = createdBy;
        CreatedAt = createdAt;
        ModifiedBy = modifiedBy;
        ModifiedAt = modifiedAt;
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

    /// <inheritdoc />
    public UserId? CreatedBy { get; private set; }

    /// <inheritdoc />
    public DateTimeOffset? CreatedAt { get; private set; }

    /// <inheritdoc />
    public UserId? ModifiedBy { get; private set; }

    /// <inheritdoc />
    public DateTimeOffset? ModifiedAt { get; private set; }

    /// <summary>
    /// Makes a beneficiary tag.
    /// </summary>
    /// <param name="name">The tag's name. Spaces around it are dropped.</param>
    /// <returns>The new tag, or why it can't be made: its name is blank or too long.</returns>
    public static Result<BeneficiaryTag, BudgetError> Create(string? name)
    {
        string? trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxNameLength)
        {
            return new InvalidBeneficiaryTagNameError(name);
        }

        return new BeneficiaryTag(
            id: BeneficiaryTagId.NewId(),
            name: trimmed,
            createdBy: null,
            createdAt: null,
            modifiedBy: null,
            modifiedAt: null);
    }

    /// <summary>
    /// Renames the tag. Its identity stays, so every line that uses it follows.
    /// </summary>
    /// <param name="name">The new name. Spaces around it are dropped.</param>
    /// <returns>Success, or why it can't be renamed: the name is blank or too long.</returns>
    public UnitResult<BudgetError> Rename(string? name)
    {
        string? trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxNameLength)
        {
            return UnitResult.Failure<BudgetError>(new InvalidBeneficiaryTagNameError(name));
        }

        Name = trimmed;
        return UnitResult.Success<BudgetError>();
    }

    /// <inheritdoc />
    public void Audit(IAuditStampFactory factory, AuditOperation operation)
    {
        AuditStamp stamp = factory.CreateStamp();
        if (operation == AuditOperation.Create)
        {
            CreatedBy = stamp.ActorId;
            CreatedAt = stamp.Timestamp;
        }

        ModifiedBy = stamp.ActorId;
        ModifiedAt = stamp.Timestamp;
    }
}
