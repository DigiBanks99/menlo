using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;
using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// Where a payslip's pay comes from: typed amounts, or its package.
/// </summary>
/// <param name="Sources">The two, as links.</param>
/// <param name="Source">The one shown.</param>
/// <param name="TypedText">What the page says about typed amounts, while they are shown; null otherwise.</param>
/// <param name="StopUrl">The address that stops working out the pay, or null when there is nothing to stop.</param>
/// <param name="Empty">What the page says while there is no package, or null.</param>
/// <param name="SetUpUrl">The address of the form that sets one up, or null.</param>
/// <param name="PackageView">The package, while it is shown; null otherwise.</param>
public sealed record BudgetPaySource(
    IReadOnlyList<MnlSegment> Sources,
    string Source,
    string? TypedText,
    string? StopUrl,
    string? Empty,
    string? SetUpUrl,
    BudgetPayPackage? PackageView)
{
    /// <summary>The value for typed amounts.</summary>
    public const string Typed = "typed";

    /// <summary>The value for a package.</summary>
    public const string Package = "package";

    /// <summary>What the browser asks before it stops.</summary>
    public const string StopConfirm = "Stop working out the pay? The cash and the funds keep what they plan, as typed amounts.";

    /// <summary>Where a payslip's pay comes from.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="pay">The payslip's pay.</param>
    /// <param name="shown">The one to show.</param>
    /// <param name="address">The page's address that shows one of the two.</param>
    /// <param name="canChange">Whether the member may change it, and a month is still open.</param>
    public static BudgetPaySource For(int year, PayslipPayDto pay, string shown, Func<string, string> address, bool canChange) => new(
        [new MnlSegment(Typed, "Typed", address(Typed)), new MnlSegment(Package, "Package", address(Package))],
        shown,
        shown != Typed ? null
            : pay.Package is null ? "You type the payslip's amounts on the budget page."
            : "The cash and the funds are worked out from the package. To type them again, stop working them out.",
        shown == Typed && pay.Package is not null && canChange ? $"{BudgetPayModel.PageUrl(year, pay.Payslip.Id)}/stop" : null,
        shown == Package && pay.Package is null ? "Type the total package and its funds, and Menlo works out the cash, the tax and the net pay." : null,
        shown == Package && pay.Package is null && canChange ? BudgetPackageFormModel.FormUrl(year, pay.Payslip.Id) : null,
        shown == Package && pay.Package is { } package ? BudgetPayPackage.For(year, pay, package, canChange) : null);
}

/// <summary>
/// A payslip's package on its page.
/// </summary>
/// <param name="Packages">The typed packages, earliest first.</param>
/// <param name="TypeUrl">The address of the form that types a real package, or null when it can't be changed.</param>
/// <param name="Month">The month whose amounts are shown, such as "March 2027".</param>
/// <param name="Funds">The funds.</param>
/// <param name="CashName">The name of the cash line.</param>
/// <param name="Cash">What is left for it.</param>
/// <param name="ChangeUrl">The address of the form that changes the funds and the cash line, or null.</param>
/// <param name="AddFundUrl">The address of that form with an empty fund, or null.</param>
public sealed record BudgetPayPackage(
    IReadOnlyList<BudgetPayTypedPackage> Packages,
    string? TypeUrl,
    string Month,
    IReadOnlyList<BudgetPayFund> Funds,
    string CashName,
    string Cash,
    string? ChangeUrl,
    string? AddFundUrl)
{
    /// <summary>The package of a payslip, with the amounts of the first month that can change and has a package.</summary>
    public static BudgetPayPackage For(int year, PayslipPayDto pay, PayslipPackageDto package, bool canChange)
    {
        int month = Math.Max(pay.FirstOpenMonth ?? PlanCalculator.MonthsInYear, package.TypedPackages[0].Month);
        string amounts = BudgetTypePackageFormModel.ActionUrl(year, pay.Payslip.Id);
        string form = BudgetPackageFormModel.FormUrl(year, pay.Payslip.Id);

        return new BudgetPayPackage(
            [
                .. package.TypedPackages.Select((typed, index) =>
                {
                    string from = BudgetPayModel.KnownMonth(year, typed.Month);
                    return new BudgetPayTypedPackage(
                        MoneyFormat.Rand(typed.Amount),
                        $"from {from}",
                        canChange && index > 0 ? $"{amounts}/{typed.Month.ToString(CultureInfo.InvariantCulture)}/remove" : null,
                        $"Remove the package of {from}",
                        $"Remove the package of {from}? The one before it counts again.");
                })
            ],
            canChange ? $"{amounts}/new" : null,
            BudgetPlanFormModel.MonthName(year, month),
            [
                .. package.Funds.Select(fund => new BudgetPayFund(
                    fund.Line.Name,
                    (fund.Percentage is { } percentage ? $"{BudgetPercentageText.Rate(percentage)}%" : "fixed") + (fund.Line.IsTaxed ? "" : ", not taxed"),
                    MoneyFormat.Rand(fund.Line.Months[month - 1])))
            ],
            package.Cash.Name,
            MoneyFormat.Rand(package.Cash.Months[month - 1]),
            canChange ? form : null,
            canChange ? $"{form}?add=true" : null);
    }
}

/// <summary>A typed package in the list.</summary>
/// <param name="Amount">The package.</param>
/// <param name="From">The month it counts from, such as "from December 2026".</param>
/// <param name="RemoveUrl">The address that removes it, or null for the first one and for a member who may not.</param>
/// <param name="RemoveLabel">The remove button's accessible name.</param>
/// <param name="RemoveConfirm">What the browser asks before removing it.</param>
public sealed record BudgetPayTypedPackage(string Amount, string From, string? RemoveUrl, string RemoveLabel, string RemoveConfirm);

/// <summary>A fund in the list.</summary>
/// <param name="Name">Its line's name.</param>
/// <param name="Share">What it takes, such as "5%, not taxed" or "fixed".</param>
/// <param name="Amount">What it plans.</param>
public sealed record BudgetPayFund(string Name, string Share, string Amount);

/// <summary>A fund as typed in the form.</summary>
/// <param name="Line">The line chosen: an ID, or "new".</param>
/// <param name="Name">The name of a new line.</param>
/// <param name="Taxed">Whether a new line is taxed: "yes" or "no", or empty while it isn't chosen.</param>
/// <param name="Share">"percentage" or "fixed".</param>
/// <param name="Value">The percentage or the amount.</param>
public sealed record BudgetPackageFundInput(string Line, string Name, string Taxed, string Share, string Value)
{
    /// <summary>The value for a new line.</summary>
    public const string NewLine = "new";

    /// <summary>The value for a percentage of the package.</summary>
    public const string Percentage = "percentage";

    /// <summary>The value for a fixed amount.</summary>
    public const string Fixed = "fixed";

    /// <summary>A fund before anything is typed.</summary>
    public static BudgetPackageFundInput Blank { get; } = new(NewLine, string.Empty, string.Empty, Percentage, string.Empty);

    /// <summary>Whether nothing was typed on it, so it counts for nothing.</summary>
    public bool IsBlank => Line is NewLine or "" && string.IsNullOrWhiteSpace(Name) && string.IsNullOrWhiteSpace(Value);
}

/// <summary>What the package form sent, as typed.</summary>
/// <param name="Month">The month of the first package: 0 to 12.</param>
/// <param name="Package">The first package.</param>
/// <param name="Cash">The cash line: an ID, "new", or empty while none is chosen.</param>
/// <param name="CashName">The name of a new cash line.</param>
/// <param name="Funds">The funds.</param>
public sealed record BudgetPackageInput(string Month, string Package, string Cash, string CashName, IReadOnlyList<BudgetPackageFundInput> Funds)
{
    private const string DefaultCashName = "Cash";

    /// <summary>The form before a package is set up: the payslip's only earning as the cash, and one empty fund.</summary>
    public static BudgetPackageInput Blank(PayslipPayDto pay, int month) => new(
        month.ToString(CultureInfo.InvariantCulture),
        string.Empty,
        pay.Earnings switch
        {
            [] => BudgetPackageFundInput.NewLine,
            [var only] => only.Id.ToString(),
            _ => string.Empty
        },
        DefaultCashName,
        [BudgetPackageFundInput.Blank]);

    /// <summary>The form for the package a payslip has.</summary>
    /// <param name="package">The package.</param>
    /// <param name="add">Whether to add an empty fund.</param>
    public static BudgetPackageInput For(PayslipPackageDto package, bool add) => new(
        string.Empty,
        string.Empty,
        package.Cash.LineId.ToString(),
        DefaultCashName,
        [
            .. package.Funds.Select(fund => new BudgetPackageFundInput(
                fund.Line.LineId.ToString(),
                string.Empty,
                string.Empty,
                fund.Percentage is null ? BudgetPackageFundInput.Fixed : BudgetPackageFundInput.Percentage,
                fund.Percentage is { } percentage ? BudgetPercentageText.Rate(percentage) : MoneyFormat.Editable(fund.Amount))),
            .. add ? [BudgetPackageFundInput.Blank] : Array.Empty<BudgetPackageFundInput>()
        ]);

    /// <summary>Reads the form.</summary>
    public static BudgetPackageInput From(IFormCollection form)
    {
        string At(string name, int index) => index < form[name].Count ? form[name][index] ?? string.Empty : string.Empty;

        return new BudgetPackageInput(
            form["month"].ToString(),
            form["package"].ToString(),
            form["cash"].ToString(),
            form["cashName"].ToString(),
            [
                .. Enumerable.Range(0, form["fundLine"].Count).Select(index => new BudgetPackageFundInput(
                    At("fundLine", index), At("fundName", index), At("fundTaxed", index), At("fundShare", index), At("fundValue", index)))
            ]);
    }

    /// <summary>What the form describes, or what is wrong with it.</summary>
    /// <param name="asksPackage">Whether the form asks for the first package.</param>
    public (SetUpPackageRequest? Request, FormErrors Errors) Validate(bool asksPackage)
    {
        FormErrors errors = FormErrors.None;
        TypedPackageDto? first = asksPackage ? ReadPackage(Month, Package, errors) : null;
        Guid cash = Guid.Empty;
        if (Cash != BudgetPackageFundInput.NewLine && !Guid.TryParse(Cash, out cash))
        {
            errors.Add("cash", "Choose the line for the cash.");
        }
        else if (Cash == BudgetPackageFundInput.NewLine && string.IsNullOrWhiteSpace(CashName))
        {
            errors.Add("cash", "Give the new line a name.");
        }

        List<FundRequest> funds = [];
        for (int index = 0; index < Funds.Count; index++)
        {
            if (Funds[index].IsBlank)
            {
                continue;
            }

            (FundRequest? fund, string? problem) = ReadFund(Funds[index]);
            if (problem is not null)
            {
                errors.Add("funds", $"Fund {(index + 1).ToString(CultureInfo.InvariantCulture)}: {problem}");
                break;
            }

            funds.Add(fund!);
        }

        return errors.IsValid
            ? (new SetUpPackageRequest(
                Cash == BudgetPackageFundInput.NewLine ? new PackageLineRequest(null, CashName) : new PackageLineRequest(cash),
                funds,
                first), errors)
            : (null, errors);
    }

    /// <summary>Reads the month and the amount of a package, and adds what is wrong with them.</summary>
    public static TypedPackageDto? ReadPackage(string monthText, string packageText, FormErrors errors)
    {
        if (!int.TryParse(monthText, NumberStyles.None, CultureInfo.InvariantCulture, out int month) || !TypedPackage.IsValidMonth(month))
        {
            errors.Add("month", "Choose the month the package counts from.");
        }

        if (!MoneyFormat.TryParse(packageText, out decimal package) || package <= 0m || !Money.IsStorable(package))
        {
            errors.Add("package", "Enter the package in rand, above R0, such as 50 000.00.");
        }

        return errors.IsValid ? new TypedPackageDto(month, package) : null;
    }

    private static (FundRequest? Fund, string? Problem) ReadFund(BudgetPackageFundInput fund)
    {
        Guid line = Guid.Empty;
        bool isNew = fund.Line == BudgetPackageFundInput.NewLine;
        if (!isNew && !Guid.TryParse(fund.Line, out line))
        {
            return (null, "Choose a line.");
        }

        if (isNew && string.IsNullOrWhiteSpace(fund.Name))
        {
            return (null, "Give the new line a name.");
        }

        if (isNew && fund.Taxed is not ("yes" or "no"))
        {
            return (null, "Choose whether it is taxed.");
        }

        PackageLineRequest request = isNew ? new PackageLineRequest(null, fund.Name, fund.Taxed == "yes") : new PackageLineRequest(line);
        if (fund.Share == BudgetPackageFundInput.Fixed)
        {
            return MoneyFormat.TryParse(fund.Value, out decimal amount) && amount >= 0m && Money.IsStorable(amount)
                ? (new FundRequest(request, null, amount), null)
                : (null, "Enter the amount in rand, such as 10.00.");
        }

        return decimal.TryParse(
                fund.Value.Trim().TrimEnd('%').TrimEnd().Replace(',', '.'),
                NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out decimal percentage)
            && Lib.Budget.ValueObjects.Percentage.IsValidRate(percentage)
                ? (new FundRequest(request, percentage, null), null)
                : (null, "Enter a percentage from 0 to 100, with up to four decimals, such as 5.");
    }
}

/// <summary>
/// The form that sets up a payslip's package, or changes its funds and cash line.
/// </summary>
/// <param name="Title">The panel's title.</param>
/// <param name="Action">Where the form posts.</param>
/// <param name="Months">The months the first package can be from; empty when the payslip has a package.</param>
/// <param name="CashLines">The payslip's earnings, and a new line.</param>
/// <param name="FundLines">The payslip's company contributions, and a new line.</param>
/// <param name="Input">What it holds.</param>
/// <param name="Notice">What saving takes away.</param>
/// <param name="Errors">What is wrong with it.</param>
public sealed record BudgetPackageFormModel(
    string Title,
    string Action,
    IReadOnlyList<MnlOption> Months,
    IReadOnlyList<MnlOption> CashLines,
    IReadOnlyList<MnlOption> FundLines,
    BudgetPackageInput Input,
    string Notice,
    FormErrors Errors)
{
    /// <summary>What a fund can take.</summary>
    public static IReadOnlyList<MnlOption> Shares { get; } =
        [new(BudgetPackageFundInput.Percentage, "% of package"), new(BudgetPackageFundInput.Fixed, "Fixed amount")];

    /// <summary>Whether a fund is taxed.</summary>
    public static IReadOnlyList<MnlOption> TaxedChoices { get; } = [new("no", "Not taxed"), new("yes", "Taxed")];

    /// <summary>The address a payslip's package is posted to.</summary>
    public static string ActionUrl(int year, Guid payslipId) => $"{BudgetPayslipToolsModel.Url(year, payslipId)}/package";

    /// <summary>The address of the form.</summary>
    public static string FormUrl(int year, Guid payslipId) => $"{ActionUrl(year, payslipId)}/edit";

    /// <summary>The months a package can be from: December of last year, then the year's own.</summary>
    public static IReadOnlyList<MnlOption> MonthsOf(int year) =>
    [
        .. Enumerable.Range(TypedPackage.DecemberBefore, PlanCalculator.MonthsInYear + 1)
            .Select(month => new MnlOption(month.ToString(CultureInfo.InvariantCulture), BudgetPayModel.KnownMonth(year, month)))
    ];

    /// <summary>The form for a payslip.</summary>
    public static BudgetPackageFormModel For(int year, PayslipPayDto pay, BudgetPackageInput input, FormErrors errors)
    {
        MnlOption newLine = new(BudgetPackageFundInput.NewLine, "A new line");
        string from = BudgetPlanFormModel.MonthName(year, pay.FirstOpenMonth ?? PlanCalculator.MonthsInYear);
        return new BudgetPackageFormModel(
            pay.Package is null ? "Set up the package" : "Change the funds and the cash",
            ActionUrl(year, pay.Payslip.Id),
            pay.Package is null ? MonthsOf(year) : [],
            [.. pay.Earnings.Select(line => new MnlOption(line.Id.ToString(), line.Name)), newLine],
            [newLine, .. pay.Contributions.Select(line => new MnlOption(line.Id.ToString(), line.Name))],
            input,
            $"From {from} on, a line you choose loses its typed amounts and percentage, because Menlo works it out. "
                + "Months before the first package, and amounts set for only one month, stay."
                + (pay.Package is null ? "" : " A line you take out keeps what it plans."),
            errors);
    }

    /// <summary>Puts a refusal at the field it is about.</summary>
    public static FormErrors ErrorsFor(BudgetError error) => error is InvalidPackageError invalid
        ? FormErrors.None.Add(FieldOf(invalid.Part), invalid.Message)
        : FormErrors.None.AddForm(error.Message);

    private static string FieldOf(PackagePart part) => part switch
    {
        PackagePart.Month => "month",
        PackagePart.Amount => "package",
        PackagePart.Cash => "cash",
        PackagePart.Funds => "funds",
        _ => throw new ArgumentOutOfRangeException(nameof(part), part, "The form has no such part.")
    };
}

/// <summary>
/// The form that types the package of a real payslip.
/// </summary>
/// <param name="Action">Where the form posts.</param>
/// <param name="CompareUrl">The address that gives the form again, for what Menlo has for the month.</param>
/// <param name="Months">The months it can be from.</param>
/// <param name="Month">The month chosen.</param>
/// <param name="Package">The package typed.</param>
/// <param name="Compare">What Menlo has for the month, and the difference.</param>
/// <param name="TaxUrl">The address of the form that adds the real tax, or null when the payslip has no tax line.</param>
/// <param name="Errors">What is wrong with it.</param>
public sealed record BudgetTypePackageFormModel(
    string Action,
    string CompareUrl,
    IReadOnlyList<MnlOption> Months,
    string Month,
    string Package,
    string Compare,
    string? TaxUrl,
    FormErrors Errors)
{
    /// <summary>The address a real package is posted to.</summary>
    public static string ActionUrl(int year, Guid payslipId) => $"{BudgetPackageFormModel.ActionUrl(year, payslipId)}/amounts";

    /// <summary>The form for a payslip.</summary>
    public static BudgetTypePackageFormModel For(int year, PayslipPayDto pay, PayslipPackageDto package, string month, string amount, FormErrors errors)
    {
        string action = ActionUrl(year, pay.Payslip.Id);
        return new BudgetTypePackageFormModel(
            action,
            $"{action}/new",
            BudgetPackageFormModel.MonthsOf(year),
            month,
            amount,
            CompareText(year, package, month, amount),
            pay.TaxLines.Count > 0 ? $"{BudgetKnownTaxFormModel.ActionUrl(year, pay.Payslip.Id)}/new" : null,
            errors);
    }

    private static string CompareText(int year, PayslipPackageDto package, string monthText, string amountText)
    {
        if (!int.TryParse(monthText, NumberStyles.None, CultureInfo.InvariantCulture, out int month) || !TypedPackage.IsValidMonth(month))
        {
            return string.Empty;
        }

        string name = BudgetPayModel.KnownMonth(year, month);
        if (package.For(month) is not { } planned)
        {
            return $"Menlo has no package for {name} yet.";
        }

        string has = $"Menlo has {MoneyFormat.Rand(planned.Amount)} for {name}.";
        if (!MoneyFormat.TryParse(amountText, out decimal amount))
        {
            return has;
        }

        decimal difference = amount - planned.Amount;
        return difference == 0m
            ? $"{has} Yours is the same."
            : $"{has} Yours is {MoneyFormat.Rand(Math.Abs(difference))} {(difference < 0m ? "less" : "more")}.";
    }
}
