using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Enums;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.GlobalVariables.Enums;
using Menlo.Lib.GlobalVariables.ValueObjects;

namespace Menlo.Lib.GlobalVariables.Entities;

/// <summary>
/// One value of a global variable, from the date it counts from until the next one starts. It has no end date.
/// </summary>
public sealed class GlobalVariableValue : IAggregateRoot<GlobalVariableValueId>, IAuditable
{
    // The value as it is kept: Kind says which type to read it as
    private string _json;

    private AuditInfo _audit;

    /// <summary>
    /// Private constructor for EF Core hydration, which fills in the value.
    /// </summary>
    private GlobalVariableValue(GlobalVariableValueId id, GlobalVariableKind kind, DateOnly countsFrom)
    {
        Id = id;
        Kind = kind;
        CountsFrom = countsFrom;
        _json = string.Empty;
    }

    private GlobalVariableValue(GlobalVariableValueId id, GlobalVariable value, DateOnly countsFrom)
        : this(id, value.Kind, countsFrom) =>
        _json = GlobalVariableJson.Write(value);

    /// <summary>
    /// Gets the unique identifier for this value.
    /// </summary>
    public GlobalVariableValueId Id { get; }

    /// <summary>
    /// Gets which variable this is a value of.
    /// </summary>
    public GlobalVariableKind Kind { get; }

    /// <summary>
    /// Gets the date the value counts from. A variable has one value for a date; where values are stored checks that,
    /// since one value can't see the others.
    /// </summary>
    public DateOnly CountsFrom { get; private set; }

    /// <summary>
    /// Gets the value.
    /// </summary>
    public GlobalVariable Value => GlobalVariableJson.Read(Kind, _json);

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
    /// Makes a value that counts from a date.
    /// </summary>
    /// <param name="value">The value, which has checked its own rules.</param>
    /// <param name="countsFrom">The date it counts from.</param>
    public static GlobalVariableValue Create(GlobalVariable value, DateOnly countsFrom) =>
        new(GlobalVariableValueId.NewId(), value, countsFrom);

    /// <summary>
    /// Corrects the value, its date, or both. It stays a value of the same variable.
    /// </summary>
    /// <param name="value">The value, which has checked its own rules.</param>
    /// <param name="countsFrom">The date it counts from.</param>
    /// <exception cref="ArgumentException">The value is of another variable.</exception>
    public void Correct(GlobalVariable value, DateOnly countsFrom)
    {
        if (value.Kind != Kind)
        {
            throw new ArgumentException($"A value of {Kind} can't become one of {value.Kind}.", nameof(value));
        }

        // The stored JSON is spaced differently, so writing the same value again would count as a change
        if (!Equals(Value.Value, value.Value))
        {
            _json = GlobalVariableJson.Write(value);
        }

        CountsFrom = countsFrom;
    }

    /// <inheritdoc />
    public void Audit(IAuditStampFactory factory, AuditOperation operation) =>
        _audit = _audit.Apply(factory.CreateStamp(), operation);
}
