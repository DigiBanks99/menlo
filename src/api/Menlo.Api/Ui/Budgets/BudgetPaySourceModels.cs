using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;
using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// Where a payslip's pay comes from: typed amounts, its package or an hourly rate.
/// </summary>
/// <param name="Sources">The three, as links.</param>
/// <param name="Source">The one shown.</param>
/// <param name="TypedText">What the page says about typed amounts, while they are shown; null otherwise.</param>
/// <param name="StopUrl">The address that stops working out the pay, or null when there is nothing to stop.</param>
/// <param name="Missing">What the page says when the payslip doesn't have the one shown; null otherwise.</param>
/// <param name="PackageView">The package, while it is shown; null otherwise.</param>
/// <param name="HourlyView">The hourly rate and hours, while they are shown; null otherwise.</param>
public sealed record BudgetPaySource(
    IReadOnlyList<MnlSegment> Sources,
    string Source,
    string? TypedText,
    string? StopUrl,
    BudgetPayMissing? Missing,
    BudgetPayPackage? PackageView,
    BudgetPayHourly? HourlyView)
{
    /// <summary>The value for typed amounts.</summary>
    public const string Typed = "typed";

    /// <summary>The value for a package.</summary>
    public const string Package = "package";

    /// <summary>The value for an hourly rate.</summary>
    public const string Hourly = "hourly";

    /// <summary>What the browser asks before it stops.</summary>
    public const string StopConfirm = "Stop working out the pay? The payslip's lines keep what they plan, as typed amounts.";

    /// <summary>Where a payslip's pay comes from.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="pay">The payslip's pay.</param>
    /// <param name="shown">The one to show.</param>
    /// <param name="address">The page's address that shows one of them.</param>
    /// <param name="canChange">Whether the member may change it, and a month is still open.</param>
    public static BudgetPaySource For(int year, PayslipPayDto pay, string shown, Func<string, string> address, bool canChange) => new(
        [
            new MnlSegment(Typed, "Typed", address(Typed)),
            new MnlSegment(Package, "Package", address(Package)),
            new MnlSegment(Hourly, "Hourly rate", address(Hourly))
        ],
        shown,
        shown != Typed ? null
            : pay.Package is not null ? "The cash and the funds are worked out from the package. To type them again, stop working them out."
            : pay.Hourly is not null ? "The pay is worked out from the hourly rate and the hours. To type it again, stop working it out."
            : "You type the payslip's amounts on the budget page.",
        shown == Typed && canChange && (pay.Package is not null || pay.Hourly is not null) ? $"{BudgetPayModel.PageUrl(year, pay.Payslip.Id)}/stop" : null,
        (shown, pay) switch
        {
            (Package, { Hourly: not null }) => new BudgetPayMissing(
                Package, "No package", "The pay is worked out from the hourly rate. To use a package, stop that first, under Typed."),
            (Package, { Package: null }) => new BudgetPayMissing(
                Package,
                "No package yet",
                "Type the total package and its funds, and Menlo works out the cash, the tax and the net pay.",
                canChange ? BudgetPackageFormModel.FormUrl(year, pay.Payslip.Id) : null,
                "Set up the package"),
            (Hourly, { Package: not null }) => new BudgetPayMissing(
                Hourly, "No hourly rate", "The pay is worked out from the package. To use an hourly rate, stop that first, under Typed."),
            (Hourly, { Hourly: null }) => new BudgetPayMissing(
                Hourly,
                "No hourly rate yet",
                "Type the rate and the hours that are paid in a month, and Menlo works out the pay, the tax and the net pay.",
                canChange ? BudgetHourlyFormModel.FormUrl(year, pay.Payslip.Id) : null,
                "Set up the hourly rate"),
            _ => null
        },
        shown == Package && pay.Package is { } package ? BudgetPayPackage.For(year, pay, package, canChange) : null,
        shown == Hourly && pay.Hourly is { } hourly ? BudgetPayHourly.For(year, pay, hourly, canChange) : null);
}

/// <summary>
/// What the page says when the payslip has no package, or no hourly rate.
/// </summary>
/// <param name="Prefix">What its test ids start with.</param>
/// <param name="Title">The title.</param>
/// <param name="Text">What it does, or what is in its place.</param>
/// <param name="SetUpUrl">The address of the form that sets it up, or null.</param>
/// <param name="SetUpLabel">The words on the button that opens it.</param>
public sealed record BudgetPayMissing(string Prefix, string Title, string Text, string? SetUpUrl = null, string SetUpLabel = "");

/// <summary>
/// The packages or the rates typed from real payslips.
/// </summary>
/// <param name="Prefix">What its ids start with.</param>
/// <param name="Items">The typed ones, earliest first.</param>
/// <param name="TypeUrl">The address of the form that types another, or null when it can't be changed.</param>
/// <param name="TypeLabel">The words on the button that opens it.</param>
public sealed record BudgetPayTypedList(string Prefix, IReadOnlyList<BudgetPayTyped> Items, string? TypeUrl, string TypeLabel)
{
    /// <summary>The list of a payslip's packages or rates.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="kind">Which of the two.</param>
    /// <param name="typed">The month and the amount of each, earliest first.</param>
    /// <param name="url">The address they are posted to.</param>
    /// <param name="canChange">Whether they can be changed.</param>
    public static BudgetPayTypedList For(int year, BudgetTypePayKind kind, IEnumerable<(int Month, string Amount)> typed, string url, bool canChange) => new(
        kind.Source,
        [
            .. typed.Select((item, index) =>
            {
                string from = BudgetPayModel.KnownMonth(year, item.Month);
                return new BudgetPayTyped(
                    item.Amount,
                    $"from {from}",
                    canChange && index > 0 ? $"{url}/{item.Month.ToString(CultureInfo.InvariantCulture)}/remove" : null,
                    $"Remove the {kind.Field} of {from}",
                    $"Remove the {kind.Field} of {from}? The one before it counts again.");
            })
        ],
        canChange ? $"{url}/new" : null,
        kind.Title);
}

/// <summary>A typed package or rate in the list.</summary>
/// <param name="Amount">The amount.</param>
/// <param name="From">The month it counts from, such as "from December 2026".</param>
/// <param name="RemoveUrl">The address that removes it, or null for the first one and for a member who may not.</param>
/// <param name="RemoveLabel">The remove button's accessible name.</param>
/// <param name="RemoveConfirm">What the browser asks before removing it.</param>
public sealed record BudgetPayTyped(string Amount, string From, string? RemoveUrl, string RemoveLabel, string RemoveConfirm);

/// <summary>
/// What is typed from a real payslip: its package or its hourly rate.
/// </summary>
/// <param name="Source">The way the pay is worked out, which the ids on the page start with.</param>
/// <param name="Field">The name of the amount's field, and what the amount is called.</param>
/// <param name="Label">The label of the amount's field.</param>
/// <param name="Title">The title of the form.</param>
/// <param name="AmountError">What the form says about a wrong amount.</param>
public sealed record BudgetTypePayKind(string Source, string Field, string Label, string Title, string AmountError)
{
    /// <summary>A real package.</summary>
    public static BudgetTypePayKind Package { get; } = new(
        BudgetPaySource.Package, "package", "Package", "Type a real package", "Enter the package in rand, above R0, such as 50 000.00.");

    /// <summary>A real hourly rate.</summary>
    public static BudgetTypePayKind Rate { get; } = new(
        BudgetPaySource.Hourly, "rate", "Rate for an hour", "Type a real rate", "Enter the rate for an hour in rand, above R0, such as 400.00.");

    /// <summary>What the ids in the form start with.</summary>
    public string Prefix => $"type-{Field}";

    /// <summary>Reads the month and the amount, and adds what is wrong with them.</summary>
    public (int Month, decimal Amount)? Read(string monthText, string amountText, FormErrors errors)
    {
        if (!int.TryParse(monthText, NumberStyles.None, CultureInfo.InvariantCulture, out int month) || !Lib.Budget.ValueObjects.KnownTax.IsValidMonth(month))
        {
            errors.Add("month", $"Choose the month the {Field} counts from.");
        }

        if (!MoneyFormat.TryParse(amountText, out decimal amount) || amount <= 0m || !Money.IsStorable(amount))
        {
            errors.Add(Field, AmountError);
        }

        return errors.IsValid ? (month, amount) : null;
    }
}

/// <summary>
/// The form that types the package or the hourly rate of a real payslip.
/// </summary>
/// <param name="Kind">Which of the two.</param>
/// <param name="Action">Where the form posts.</param>
/// <param name="CompareUrl">The address that gives the form again, for what Menlo has for the month.</param>
/// <param name="Months">The months it can be from.</param>
/// <param name="Month">The month chosen.</param>
/// <param name="Amount">The amount typed.</param>
/// <param name="Compare">What Menlo has for the month, and the difference.</param>
/// <param name="TaxUrl">The address of the form that adds the real tax, or null when the payslip has no tax line.</param>
/// <param name="Errors">What is wrong with it.</param>
public sealed record BudgetTypePayFormModel(
    BudgetTypePayKind Kind,
    string Action,
    string CompareUrl,
    IReadOnlyList<MnlOption> Months,
    string Month,
    string Amount,
    string Compare,
    string? TaxUrl,
    FormErrors Errors)
{
    /// <summary>The form for a payslip.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="pay">The payslip's pay.</param>
    /// <param name="kind">Which of the two it types.</param>
    /// <param name="action">Where it posts.</param>
    /// <param name="has">What Menlo has for a month, or null before the first one.</param>
    /// <param name="month">The month chosen.</param>
    /// <param name="amount">The amount typed.</param>
    /// <param name="errors">What is wrong with it.</param>
    public static BudgetTypePayFormModel For(
        int year,
        PayslipPayDto pay,
        BudgetTypePayKind kind,
        string action,
        Func<int, decimal?> has,
        string month,
        string amount,
        FormErrors errors) => new(
            kind,
            action,
            $"{action}/new",
            BudgetPackageFormModel.MonthsOf(year),
            month,
            amount,
            CompareText(year, kind, has, month, amount),
            pay.TaxLines.Count > 0 ? $"{BudgetKnownTaxFormModel.ActionUrl(year, pay.Payslip.Id)}/new" : null,
            errors);

    private static string CompareText(int year, BudgetTypePayKind kind, Func<int, decimal?> hasFor, string monthText, string amountText)
    {
        if (!int.TryParse(monthText, NumberStyles.None, CultureInfo.InvariantCulture, out int month) || !Lib.Budget.ValueObjects.KnownTax.IsValidMonth(month))
        {
            return string.Empty;
        }

        string name = BudgetPayModel.KnownMonth(year, month);
        if (hasFor(month) is not { } planned)
        {
            return $"Menlo has no {kind.Field} for {name} yet.";
        }

        string has = $"Menlo has {MoneyFormat.Rand(planned)} for {name}.";
        if (!MoneyFormat.TryParse(amountText, out decimal amount))
        {
            return has;
        }

        decimal difference = amount - planned;
        return difference == 0m
            ? $"{has} Yours is the same."
            : $"{has} Yours is {MoneyFormat.Rand(Math.Abs(difference))} {(difference < 0m ? "less" : "more")}.";
    }
}
