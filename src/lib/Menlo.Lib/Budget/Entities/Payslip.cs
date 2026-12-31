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

    private readonly List<Fund> _funds = [];
    private readonly List<TypedPackage> _typedPackages = [];

    /// <summary>
    /// Gets the funds that come out of the package, in no order. Read them from <see cref="Package"/>.
    /// </summary>
    public IReadOnlyList<Fund> Funds => _funds.AsReadOnly();

    /// <summary>
    /// Gets the packages typed from real payslips, in no order. Read them from <see cref="Package"/>.
    /// </summary>
    public IReadOnlyList<TypedPackage> TypedPackages => _typedPackages.AsReadOnly();

    /// <summary>
    /// Gets the earning that plans what is left of the package, or <see langword="null"/> when the pay isn't worked out
    /// from a package.
    /// </summary>
    public LineId? CashLineId { get; private set; }

    /// <summary>
    /// Gets how the pay comes from its total package, or <see langword="null"/> when its lines are typed.
    /// </summary>
    public PackagePay? Package => CashLineId is { } cash ? new PackagePay(cash, _funds, _typedPackages) : null;

    private readonly List<HourlyRate> _hourlyRates = [];
    private readonly List<PaidHours> _paidHours = [];

    /// <summary>
    /// Gets the hourly rates typed from real payslips, in no order. Read them from <see cref="Hourly"/>.
    /// </summary>
    public IReadOnlyList<HourlyRate> HourlyRates => _hourlyRates.AsReadOnly();

    /// <summary>
    /// Gets the hours that are paid in each month, in no order. Read them from <see cref="Hourly"/>.
    /// </summary>
    public IReadOnlyList<PaidHours> PaidHours => _paidHours.AsReadOnly();

    /// <summary>
    /// Gets the earning that plans the hours times the rate, or <see langword="null"/> when the pay isn't worked out from
    /// an hourly rate.
    /// </summary>
    public LineId? HourlyLineId { get; private set; }

    /// <summary>
    /// Gets how the pay comes from an hourly rate, or <see langword="null"/> when it has none.
    /// </summary>
    public HourlyPay? Hourly => HourlyLineId is { } line ? new HourlyPay(line, _hourlyRates, _paidHours) : null;

    /// <summary>
    /// Gets how the pay is worked out, from the package or the hourly rate, or <see langword="null"/> when its lines are
    /// typed.
    /// </summary>
    public WorkedOutPay? Pay => (WorkedOutPay?)Package ?? Hourly;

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

    /// <summary>
    /// Sets the cash line and the funds that come out of the package. Only the budget calls this, once it has checked its
    /// rules.
    /// </summary>
    internal void SetPackageLines(LineId cashLineId, IReadOnlyList<(LineId LineId, FundShare Share)> funds)
    {
        CashLineId = cashLineId;
        _funds.RemoveAll(fund => !funds.Any(given => given.LineId == fund.LineId));
        for (int position = 0; position < funds.Count; position++)
        {
            (LineId lineId, FundShare share) = funds[position];
            if (_funds.Find(fund => fund.LineId == lineId) is { } existing)
            {
                existing.Change(share, position);
            }
            else
            {
                _funds.Add(new Fund(lineId, share, position));
            }
        }
    }

    /// <summary>
    /// Adds a typed package, or replaces the one from the same month. Only the budget calls this, once it has checked its
    /// rules.
    /// </summary>
    internal TypedPackage SetTypedPackage(int month, Money amount)
    {
        TypedPackage? typed = _typedPackages.Find(p => p.Month == month);
        if (typed is null)
        {
            typed = new TypedPackage(month, amount);
            _typedPackages.Add(typed);
        }
        else
        {
            typed.Amount = amount;
        }

        return typed;
    }

    /// <summary>
    /// Removes the typed package from a month. Only the budget calls this, and never for the first one.
    /// </summary>
    internal void RemoveTypedPackage(int month) => _typedPackages.RemoveAll(p => p.Month == month);

    /// <summary>
    /// Sets the earning that plans the hours times the rate. Only the budget calls this, once it has checked its rules.
    /// </summary>
    internal void SetHourlyLine(LineId lineId) => HourlyLineId = lineId;

    /// <summary>
    /// Adds an hourly rate, or replaces the one from the same month. Only the budget calls this, once it has checked its
    /// rules.
    /// </summary>
    internal HourlyRate SetHourlyRate(int month, Money amount)
    {
        HourlyRate? rate = _hourlyRates.Find(r => r.Month == month);
        if (rate is null)
        {
            rate = new HourlyRate(month, amount);
            _hourlyRates.Add(rate);
        }
        else
        {
            rate.Amount = amount;
        }

        return rate;
    }

    /// <summary>
    /// Removes the hourly rate from a month. Only the budget calls this, and never for the first one.
    /// </summary>
    internal void RemoveHourlyRate(int month) => _hourlyRates.RemoveAll(r => r.Month == month);

    /// <summary>
    /// Sets the hours that are paid in a month. Only the budget calls this, once it has checked its rules.
    /// </summary>
    internal void SetHours(int month, decimal hours)
    {
        if (_paidHours.Find(paid => paid.Month == month) is { } paid)
        {
            paid.Hours = hours;
        }
        else
        {
            _paidHours.Add(new PaidHours(month, hours));
        }
    }

    /// <summary>
    /// Stops working out the pay, from a package or an hourly rate. Only the budget calls this.
    /// </summary>
    internal void ForgetPay()
    {
        CashLineId = null;
        _funds.Clear();
        _typedPackages.Clear();
        HourlyLineId = null;
        _hourlyRates.Clear();
        _paidHours.Clear();
    }

    /// <inheritdoc />
    public void Audit(IAuditStampFactory factory, AuditOperation operation) =>
        _audit = _audit.Apply(factory.CreateStamp(), operation);
}
