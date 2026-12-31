using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;
using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// A payslip's page: how its pay and its tax are worked out, and its taxable earnings, tax and net pay in each month.
/// </summary>
/// <param name="Title">The payslip's name.</param>
/// <param name="Owner">The name of the member it belongs to.</param>
/// <param name="Eyebrow">Which budget it is in, such as "2027 budget".</param>
/// <param name="Url">The address of this state, which the page reloads when the budget changes.</param>
/// <param name="CloseUrl">The address of the year's budget.</param>
/// <param name="Pay">How the pay is worked out.</param>
/// <param name="Ways">The two ways to work out the tax, as links.</param>
/// <param name="Way">The way shown.</param>
/// <param name="NoTaxLine">What the page says when the payslip has no tax line, or null.</param>
/// <param name="Percentages">What each tax line follows, while the percentage is shown; null otherwise.</param>
/// <param name="KnownTaxes">The known taxes, while they are shown; null otherwise.</param>
/// <param name="Months">The pay in each month.</param>
public sealed record BudgetPayModel(
    string Title,
    string Owner,
    string Eyebrow,
    string Url,
    string CloseUrl,
    BudgetPaySource Pay,
    IReadOnlyList<MnlSegment> Ways,
    string Way,
    string? NoTaxLine,
    BudgetPayPercentages? Percentages,
    BudgetPayKnownTaxes? KnownTaxes,
    IReadOnlyList<BudgetPayMonth> Months)
{
    /// <summary>The id of the part of the page that reloads.</summary>
    public const string RegionId = "budget-pay";

    /// <summary>The value of the way that takes a percentage of the gross.</summary>
    public const string PercentageWay = "percentage";

    /// <summary>The value of the way that starts from the last known tax.</summary>
    public const string KnownWay = "known";

    /// <summary>The address of a payslip's page.</summary>
    public static string PageUrl(int year, Guid payslipId) => $"{BudgetPayslipToolsModel.Url(year, payslipId)}/pay";

    /// <summary>The page for a payslip.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="pay">The payslip's pay.</param>
    /// <param name="members">The members who have signed in.</param>
    /// <param name="way">The way the address asks for; anything else shows the way the tax is worked out now.</param>
    /// <param name="source">Where the address asks the pay to come from; anything else shows where it comes from now.</param>
    /// <param name="canEdit">Whether the member may change the budget.</param>
    public static BudgetPayModel For(int year, PayslipPayDto pay, IReadOnlyList<MemberDto> members, string? way, string? source, bool canEdit)
    {
        string url = PageUrl(year, pay.Payslip.Id);
        string shown = way is PercentageWay or KnownWay ? way : pay.KnownTaxes.Count > 0 ? KnownWay : PercentageWay;
        string shownPay = source is BudgetPaySource.Typed or BudgetPaySource.Package or BudgetPaySource.Hourly ? source
            : pay.Package is not null ? BudgetPaySource.Package
            : pay.Hourly is not null ? BudgetPaySource.Hourly
            : BudgetPaySource.Typed;
        string Address(string tax, string from) => $"{url}?way={tax}&pay={from}";
        bool canChange = canEdit && pay.FirstOpenMonth is not null;

        return new BudgetPayModel(
            pay.Payslip.Name,
            members.FirstOrDefault(member => member.Id == pay.Payslip.OwnerId)?.DisplayName ?? string.Empty,
            $"{year.ToString(CultureInfo.InvariantCulture)} budget",
            Address(shown, shownPay),
            new BudgetQuery(year).Url(),
            BudgetPaySource.For(year, pay, shownPay, from => Address(shown, from), canChange),
            [
                new MnlSegment(PercentageWay, "Percentage of gross", Address(PercentageWay, shownPay)),
                new MnlSegment(KnownWay, "Last known tax", Address(KnownWay, shownPay))
            ],
            shown,
            pay.TaxLines.Count == 0 ? "This payslip has no tax line. Add one to a category on the budget page, and choose Tax as what it is on the payslip." : null,
            shown == PercentageWay && pay.TaxLines.Count > 0 ? BudgetPayPercentages.For(year, pay, canChange) : null,
            shown == KnownWay && pay.TaxLines.Count > 0 ? BudgetPayKnownTaxes.For(year, pay, canChange) : null,
            [
                .. pay.Months.Select(month => new BudgetPayMonth(
                    CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(month.Month),
                    MoneyFormat.Rand(month.TaxableIncome),
                    MoneyFormat.Rand(month.Tax),
                    MoneyFormat.Rand(month.NetPay)))
            ]);
    }

    /// <summary>What a change did to the net pay, such as "Net pay becomes R 30 757.00 from March 2027, R 243.00 less."</summary>
    public static string NetPayText(int year, NetPayChangeDto? change) => change is null
        ? "The net pay stays the same."
        : $"Net pay becomes {MoneyFormat.Rand(change.NetPay)} from {BudgetPlanFormModel.MonthName(year, change.FromMonth)}, "
            + $"{MoneyFormat.Rand(Math.Abs(change.Difference))} {(change.Difference < 0 ? "less" : "more")} than before.";

    /// <summary>What a change did to the net pay of the whole year, such as "Net pay for 2027 becomes R 302 400.00, R 4 800.00 less than before."</summary>
    public static string YearNetPayText(int year, NetPayChangeDto? change)
    {
        if (change is null)
        {
            return "The net pay stays the same.";
        }

        string becomes = $"Net pay for {year.ToString(CultureInfo.InvariantCulture)}";
        return change.YearDifference == 0m
            ? $"{becomes} stays {MoneyFormat.Rand(change.YearNetPay)}."
            : $"{becomes} becomes {MoneyFormat.Rand(change.YearNetPay)}, "
                + $"{MoneyFormat.Rand(Math.Abs(change.YearDifference))} {(change.YearDifference < 0 ? "less" : "more")} than before.";
    }

    /// <summary>The month a known tax is from, such as "December 2026".</summary>
    public static string KnownMonth(int year, int month) => month == KnownTax.DecemberBefore
        ? BudgetPlanFormModel.MonthName(year - 1, PlanCalculator.MonthsInYear)
        : BudgetPlanFormModel.MonthName(year, month);
}

/// <summary>A payslip's pay in a month.</summary>
/// <param name="Month">The month's name.</param>
/// <param name="TaxableIncome">The taxable earnings.</param>
/// <param name="Tax">The tax.</param>
/// <param name="NetPay">The net pay.</param>
public sealed record BudgetPayMonth(string Month, string TaxableIncome, string Tax, string NetPay);

/// <summary>
/// What each tax line follows.
/// </summary>
/// <param name="Lines">The tax lines.</param>
/// <param name="Note">What to do first to use a percentage, or null.</param>
public sealed record BudgetPayPercentages(IReadOnlyList<BudgetPayPercentageLine> Lines, string? Note)
{
    /// <summary>The tax lines of a payslip.</summary>
    public static BudgetPayPercentages For(int year, PayslipPayDto pay, bool canChange) => new(
        [
            .. pay.TaxLines.Select(line => new BudgetPayPercentageLine(
                line.Name,
                line.Id == pay.KnownTaxLineId ? "Worked out from the last known tax"
                    : line.Percentage is { } percentage ? BudgetPercentageText.Of(percentage)
                    : "Typed amounts",
                canChange && line.Id != pay.KnownTaxLineId ? BudgetAdjustPanelModel.Url(year, line.Id) : null,
                $"Change {line.Name}"))
        ],
        pay.KnownTaxLineId is null ? null : "To use a percentage instead, remove every known tax first.");
}

/// <summary>A tax line and what it follows.</summary>
/// <param name="Name">The line's name.</param>
/// <param name="Follows">What it plans, such as "32.8002% of Main job gross".</param>
/// <param name="AdjustUrl">The address of the panel that changes it, or null when it can't be changed here.</param>
/// <param name="AdjustLabel">The accessible name of the button that opens it.</param>
public sealed record BudgetPayPercentageLine(string Name, string Follows, string? AdjustUrl, string AdjustLabel);

/// <summary>
/// The payslip's known taxes.
/// </summary>
/// <param name="Items">The known taxes, earliest first.</param>
/// <param name="Empty">What the list says while there are none, or null.</param>
/// <param name="AddUrl">The address of the form that adds one, or null when nothing can be added.</param>
public sealed record BudgetPayKnownTaxes(IReadOnlyList<BudgetPayKnownTax> Items, string? Empty, string? AddUrl)
{
    /// <summary>The known taxes of a payslip.</summary>
    public static BudgetPayKnownTaxes For(int year, PayslipPayDto pay, bool canChange)
    {
        string url = BudgetKnownTaxFormModel.ActionUrl(year, pay.Payslip.Id);
        return new BudgetPayKnownTaxes(
            [
                .. pay.KnownTaxes.Select((known, index) =>
                {
                    string month = BudgetPayModel.KnownMonth(year, known.Month);
                    return new BudgetPayKnownTax(
                        month,
                        MoneyFormat.Rand(known.Tax),
                        $"on {MoneyFormat.Rand(known.TaxableIncome)}",
                        $"top rate {BudgetPercentageText.Rate(known.TopRate)}%",
                        canChange ? $"{url}/{known.Month.ToString(CultureInfo.InvariantCulture)}/remove" : null,
                        $"Remove the known tax of {month}",
                        pay.KnownTaxes.Count == 1
                            ? $"Remove the known tax of {month}? The tax keeps what it plans, as typed amounts."
                            : $"Remove the known tax of {month}?");
                })
            ],
            pay.KnownTaxes.Count == 0
                ? "Type the tax of a real payslip, and the tax follows every change in the taxable earnings from then on."
                : null,
            canChange ? $"{url}/new" : null);
    }
}

/// <summary>A known tax in the list.</summary>
/// <param name="Month">The month it is from.</param>
/// <param name="Tax">The tax.</param>
/// <param name="TaxableIncome">The taxable earnings, such as "on R 48 500.00".</param>
/// <param name="TopRate">The top rate, such as "top rate 40%".</param>
/// <param name="RemoveUrl">The address that removes it, or null when the member may not.</param>
/// <param name="RemoveLabel">The remove button's accessible name.</param>
/// <param name="RemoveConfirm">What the browser asks before removing it.</param>
public sealed record BudgetPayKnownTax(
    string Month,
    string Tax,
    string TaxableIncome,
    string TopRate,
    string? RemoveUrl,
    string RemoveLabel,
    string RemoveConfirm);

/// <summary>What the known tax form sent, as typed.</summary>
/// <param name="Month">The month chosen: 0 to 12.</param>
/// <param name="Tax">The tax.</param>
/// <param name="TaxableIncome">The taxable earnings.</param>
/// <param name="TopRate">The top rate.</param>
/// <param name="LineId">The tax line chosen, when the form asks.</param>
public sealed record BudgetKnownTaxInput(string Month, string Tax, string TaxableIncome, string TopRate, string LineId)
{
    /// <summary>Reads the form.</summary>
    public static BudgetKnownTaxInput From(IFormCollection form) => new(
        form["month"].ToString(),
        form["tax"].ToString(),
        form["taxableIncome"].ToString(),
        form["topRate"].ToString(),
        form["lineId"].ToString());

    /// <summary>The known tax the form describes, or what is wrong with it.</summary>
    /// <param name="asksLine">Whether the form asks which tax line it is for.</param>
    public (SetKnownTaxRequest? Request, FormErrors Errors) Validate(bool asksLine)
    {
        FormErrors errors = FormErrors.None;
        if (!int.TryParse(Month, NumberStyles.None, CultureInfo.InvariantCulture, out int month) || !KnownTax.IsValidMonth(month))
        {
            errors = errors.Add("month", "Choose the month of the payslip.");
        }

        decimal tax = AmountOf(Tax, "tax", "Enter the tax in rand, such as 15 000.00.");
        decimal taxable = AmountOf(TaxableIncome, "taxableIncome", "Enter the taxable earnings in rand, such as 48 500.00.");
        if (!decimal.TryParse(
                TopRate.Trim().TrimEnd('%').TrimEnd().Replace(',', '.'),
                NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out decimal rate)
            || !Percentage.IsValidRate(rate))
        {
            errors = errors.Add("topRate", "Enter a rate from 0 to 100, with up to four decimals, such as 40.");
        }

        Guid line = Guid.Empty;
        if (asksLine && !Guid.TryParse(LineId, out line))
        {
            errors = errors.Add("lineId", "Choose which tax line it is for.");
        }

        return errors.IsValid
            ? (new SetKnownTaxRequest(month, tax, taxable, rate, asksLine ? line : null), errors)
            : (null, errors);

        decimal AmountOf(string text, string field, string message)
        {
            if (!MoneyFormat.TryParse(text, out decimal amount) || !Money.IsStorable(amount))
            {
                errors = errors.Add(field, message);
            }
            else if (amount < 0)
            {
                errors = errors.Add(field, "An amount can't be below zero.");
            }

            return amount;
        }
    }
}

/// <summary>
/// The form that adds a known tax to a payslip.
/// </summary>
/// <param name="Action">Where the form posts.</param>
/// <param name="RefreshUrl">The address that gives the form again for another month, for its taxable earnings.</param>
/// <param name="Months">The months the payslip can be from: December of last year, then the year's own.</param>
/// <param name="TaxLines">The payslip's tax lines, when the form asks which one; empty otherwise.</param>
/// <param name="Input">What it holds.</param>
/// <param name="Notice">What saving takes away, or null.</param>
/// <param name="Errors">What is wrong with it.</param>
public sealed record BudgetKnownTaxFormModel(
    string Action,
    string RefreshUrl,
    IReadOnlyList<MnlOption> Months,
    IReadOnlyList<MnlOption> TaxLines,
    BudgetKnownTaxInput Input,
    string? Notice,
    FormErrors Errors)
{
    /// <summary>The address a payslip's known taxes are posted to.</summary>
    public static string ActionUrl(int year, Guid payslipId) => $"{BudgetPayslipToolsModel.Url(year, payslipId)}/tax";

    /// <summary>Whether the form asks which tax line it is for: the payslip has several, and none is worked out yet.</summary>
    public static bool AsksLine(PayslipPayDto pay) => pay.KnownTaxLineId is null && pay.TaxLines.Count > 1;

    /// <summary>The form for a payslip.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="pay">The payslip's pay.</param>
    /// <param name="input">What it holds.</param>
    /// <param name="errors">What is wrong with it.</param>
    public static BudgetKnownTaxFormModel For(int year, PayslipPayDto pay, BudgetKnownTaxInput input, FormErrors errors)
    {
        string action = ActionUrl(year, pay.Payslip.Id);
        string from = BudgetPlanFormModel.MonthName(year, pay.FirstOpenMonth ?? PlanCalculator.MonthsInYear);
        return new BudgetKnownTaxFormModel(
            action,
            $"{action}/new",
            [
                .. Enumerable.Range(KnownTax.DecemberBefore, PlanCalculator.MonthsInYear + 1)
                    .Select(month => new MnlOption(month.ToString(CultureInfo.InvariantCulture), BudgetPayModel.KnownMonth(year, month)))
            ],
            AsksLine(pay) ? [.. pay.TaxLines.Select(line => new MnlOption(line.Id.ToString(), line.Name))] : [],
            input,
            pay.KnownTaxLineId is null
                ? $"The tax line's percentage and typed changes go from {from} on. An amount set for only one month stays."
                : null,
            errors);
    }
}
