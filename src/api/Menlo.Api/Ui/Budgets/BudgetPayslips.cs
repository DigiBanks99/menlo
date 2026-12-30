using Menlo.Api.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// A row of a payslip block: a line of the payslip, or one of its totals.
/// </summary>
/// <param name="Label">The line's name, or the total's.</param>
/// <param name="Kind">"earning", "companyContribution", "deductionBeforeTax", "tax" or "deductionAfterTax" for a line;
/// "taxable" or "net" for a total. The CSS styles a total.</param>
/// <param name="Months">The amount in each month, January first.</param>
/// <param name="Total">The amount for the year.</param>
/// <param name="Layers">For each month, the letters naming the layers that shaped a line's amount, or null; null for a
/// total.</param>
public sealed record BudgetPayslipRow(
    string Label,
    string Kind,
    IReadOnlyList<string> Months,
    string Total,
    IReadOnlyList<BudgetLayerLetters?>? Layers = null)
{
    /// <summary>The letters of a month, or null when there are none.</summary>
    public BudgetLayerLetters? LayersIn(int index) => Layers is { } layers && index < layers.Count ? layers[index] : null;

    /// <summary>Whether the row is a total, taxable income or net pay, not a line.</summary>
    public bool IsTotal => Kind is "taxable" or "net";
}

/// <summary>
/// A group of rows under a heading, such as the earnings.
/// </summary>
/// <param name="Heading">What the group is, such as "Earnings".</param>
/// <param name="Rows">Its rows.</param>
public sealed record BudgetPayslipGroup(string Heading, IReadOnlyList<BudgetPayslipRow> Rows);

/// <summary>
/// A payslip's rows as the grid shows them under its payslip row: its earnings, company contributions and deductions
/// before tax, then taxable income, then tax and deductions after tax, then net pay.
/// </summary>
/// <param name="Id">The payslip's ID.</param>
/// <param name="Name">Its name.</param>
/// <param name="Months">The month heads, such as "Jan"; the grid and the month table have their own, so they leave it empty.</param>
/// <param name="Groups">The rows, grouped, in the order a payslip reads.</param>
public sealed record BudgetPayslipBlockModel(Guid Id, string Name, IReadOnlyList<string> Months, IReadOnlyList<BudgetPayslipGroup> Groups)
{
    private static readonly (PayslipKind Kind, string Key, string Heading)[] Before =
    [
        (PayslipKind.Earning, "earning", "Earnings"),
        (PayslipKind.CompanyContribution, "companyContribution", "Company contributions"),
        (PayslipKind.DeductionBeforeTax, "deductionBeforeTax", "Deductions before tax")
    ];

    private static readonly (PayslipKind Kind, string Key, string Heading)[] After =
    [
        (PayslipKind.Tax, "tax", "Tax"),
        (PayslipKind.DeductionAfterTax, "deductionAfterTax", "Deductions after tax")
    ];

    /// <summary>The block for a payslip of a view.</summary>
    /// <param name="payslip">The payslip, with its lines and what they plan.</param>
    /// <param name="monthNames">The short names of the year's months.</param>
    /// <param name="layers">The letters of each line's months, by the line's ID.</param>
    public static BudgetPayslipBlockModel For(
        ViewPayslipDto payslip,
        IReadOnlyList<string> monthNames,
        IReadOnlyDictionary<Guid, IReadOnlyList<BudgetLayerLetters?>> layers)
    {
        List<BudgetPayslipGroup> groups = [.. Of(payslip, Before, layers)];
        groups.Add(new BudgetPayslipGroup("Taxable income", [Total("Taxable income", "taxable", payslip.TaxableIncome)]));
        groups.AddRange(Of(payslip, After, layers));
        groups.Add(new BudgetPayslipGroup("Net pay", [Total("Net pay", "net", payslip.NetPay)]));

        return new BudgetPayslipBlockModel(payslip.Id, payslip.Name, monthNames, groups);
    }

    /// <summary>The kinds a payslip line can be, for the line form's choice.</summary>
    public static IReadOnlyList<MnlOption> KindOptions { get; } =
    [
        .. Before.Concat(After).Select(kind => new MnlOption(kind.Kind.ToString(), KindLabel(kind.Kind)))
    ];

    /// <summary>What a kind is called in the line form.</summary>
    public static string KindLabel(PayslipKind kind) => kind switch
    {
        PayslipKind.Earning => "Earning",
        PayslipKind.CompanyContribution => "Company contribution",
        PayslipKind.DeductionBeforeTax => "Deduction before tax",
        PayslipKind.Tax => "Tax",
        _ => "Deduction after tax"
    };

    private static IEnumerable<BudgetPayslipGroup> Of(
        ViewPayslipDto payslip,
        (PayslipKind Kind, string Key, string Heading)[] kinds,
        IReadOnlyDictionary<Guid, IReadOnlyList<BudgetLayerLetters?>> layers)
    {
        foreach ((PayslipKind kind, string key, string heading) in kinds)
        {
            BudgetPayslipRow[] rows =
            [
                .. payslip.Lines
                    .Where(line => !line.IsNetPay && line.Kind == kind.ToString())
                    .Select(line => Total(line.Line.Name, key, line.Line.Planned) with { Layers = layers.GetValueOrDefault(line.Line.LineId) })
            ];

            if (rows.Length > 0)
            {
                yield return new BudgetPayslipGroup(heading, rows);
            }
        }
    }

    private static BudgetPayslipRow Total(string label, string kind, IReadOnlyList<decimal> amounts) =>
        new(label, kind, [.. amounts.Select(MoneyFormat.Rand)], MoneyFormat.Rand(amounts.Sum()));
}
