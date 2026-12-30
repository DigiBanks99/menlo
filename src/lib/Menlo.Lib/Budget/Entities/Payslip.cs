using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.Enums;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// One of a member's payslips: the earnings, contributions, deductions and tax that make up what they are paid. A
/// member can have several, such as one per employer. A payslip is part of its budget and is only changed through it.
/// Its lines are budget lines that carry a <see cref="PayslipKind"/>, and its net pay is a line of its own, made with
/// the payslip.
/// </summary>
public sealed class Payslip : IEntity<PayslipId>, IAuditable
{
    /// <summary>The longest name a payslip can have.</summary>
    public const int MaxNameLength = 90;

    /// <summary>
    /// Private constructor for EF Core hydration.
    /// </summary>
    private Payslip(
        PayslipId id,
        BudgetId budgetId,
        UserId ownerId,
        string name,
        LineId netPayLineId)
    {
        Id = id;
        BudgetId = budgetId;
        OwnerId = ownerId;
        Name = name;
        NetPayLineId = netPayLineId;
    }

    /// <summary>
    /// Gets the unique identifier for this payslip.
    /// </summary>
    public PayslipId Id { get; }

    /// <summary>
    /// Gets the ID of the budget this payslip belongs to.
    /// </summary>
    public BudgetId BudgetId { get; }

    /// <summary>
    /// Gets the member the payslip belongs to.
    /// </summary>
    public UserId OwnerId { get; }

    /// <summary>
    /// Gets the payslip's name, a label such as "Main job".
    /// </summary>
    public string Name { get; private set; }

    /// <summary>
    /// Gets the ID of the payslip's net pay, a line made with the payslip.
    /// </summary>
    public LineId NetPayLineId { get; }

    private readonly List<KnownTax> _knownTaxes = [];

    /// <summary>
    /// Gets the tax of the real payslips the member typed in, at most one for a month.
    /// </summary>
    public IReadOnlyList<KnownTax> KnownTaxes => _knownTaxes.AsReadOnly();

    /// <summary>
    /// Gets the tax line worked out from <see cref="KnownTaxes"/>, or <see langword="null"/> when there are none.
    /// </summary>
    public LineId? KnownTaxLineId { get; private set; }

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
    /// Makes a payslip for a budget. Only the budget calls this, once it has checked its rules.
    /// </summary>
    internal static Payslip Create(BudgetId budgetId, UserId ownerId, string name, LineId netPayLineId) => new(
        id: PayslipId.NewId(),
        budgetId: budgetId,
        ownerId: ownerId,
        name: name,
        netPayLineId: netPayLineId);

    /// <summary>
    /// Renames the payslip. Only the budget calls this, once it has checked the name.
    /// </summary>
    internal void Rename(string name) => Name = name;

    /// <summary>
    /// Adds a known tax, or replaces the one from the same month. Only the budget calls this, once it has checked its
    /// rules.
    /// </summary>
    internal KnownTax SetKnownTax(LineId lineId, int month, Money tax, Money taxableIncome, decimal topRate)
    {
        KnownTaxLineId = lineId;
        KnownTax? known = _knownTaxes.Find(k => k.Month == month);
        if (known is null)
        {
            known = new KnownTax(month, tax, taxableIncome, topRate);
            _knownTaxes.Add(known);
        }
        else
        {
            known.Tax = tax;
            known.TaxableIncome = taxableIncome;
            known.TopRate = topRate;
        }

        return known;
    }

    /// <summary>
    /// Removes the known tax from a month. Without any left, no line is worked out from them. Only the budget calls this.
    /// </summary>
    /// <returns>Whether there was one.</returns>
    internal bool RemoveKnownTax(int month)
    {
        bool removed = _knownTaxes.RemoveAll(k => k.Month == month) > 0;
        if (_knownTaxes.Count == 0)
        {
            KnownTaxLineId = null;
        }

        return removed;
    }

    /// <summary>
    /// Forgets every known tax, when the tax line they are for is removed. Only the budget calls this.
    /// </summary>
    internal void ForgetKnownTaxes()
    {
        _knownTaxes.Clear();
        KnownTaxLineId = null;
    }

    /// <inheritdoc />
    public void Audit(IAuditStampFactory factory, AuditOperation operation) =>
        _audit = _audit.Apply(factory.CreateStamp(), operation);
}
