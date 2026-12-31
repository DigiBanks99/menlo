using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;
using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// A payslip's hourly rate and hours on its page.
/// </summary>
/// <param name="Rates">The typed rates.</param>
/// <param name="LineName">The name of the line they work out.</param>
/// <param name="ChangeUrl">The address of the form that chooses another line, or null when it can't be changed.</param>
/// <param name="Hours">The hours of each month.</param>
public sealed record BudgetPayHourly(BudgetPayTypedList Rates, string LineName, string? ChangeUrl, BudgetHoursFormModel Hours)
{
    /// <summary>The hourly rate and hours of a payslip.</summary>
    public static BudgetPayHourly For(int year, PayslipPayDto pay, PayslipHourlyDto hourly, bool canChange) => new(
        BudgetPayTypedList.For(
            year,
            BudgetTypePayKind.Rate,
            hourly.Rates.Select(rate => (rate.Month, $"{MoneyFormat.Rand(rate.Amount)} an hour")),
            BudgetHourlyFormModel.RatesUrl(year, pay.Payslip.Id),
            canChange),
        hourly.Line.Name,
        canChange ? BudgetHourlyFormModel.FormUrl(year, pay.Payslip.Id) : null,
        BudgetHoursFormModel.For(year, pay, hourly, BudgetHoursInput.For(hourly), FormErrors.None, canChange));
}

/// <summary>Reads and writes hours the way a person types them.</summary>
public static class BudgetHoursText
{
    /// <summary>What a wrong number of hours is told.</summary>
    public const string Problem = "Enter hours from 0 to 744, with up to two decimals, such as 80.";

    /// <summary>Hours for an input or for reading, such as "80" or "7.5".</summary>
    public static string Of(decimal hours) => hours.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>Reads hours, or gives null for what a month can't have.</summary>
    public static decimal? Read(string text) => MoneyFormat.TryParse(text, out decimal hours) && PaidHours.IsValid(hours) ? hours : null;
}

/// <summary>What the hours form sent, as typed.</summary>
/// <param name="Every">The number for every month.</param>
/// <param name="Months">The hours of the twelve months, January first; null for a month that wasn't sent.</param>
public sealed record BudgetHoursInput(string Every, IReadOnlyList<string?> Months)
{
    /// <summary>The name of a month's field, such as "hours-3".</summary>
    public static string Field(int month) => $"hours-{month.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The form for the hours a payslip has.</summary>
    public static BudgetHoursInput For(PayslipHourlyDto hourly) => new(string.Empty, [.. hourly.Hours.Select(BudgetHoursText.Of)]);

    /// <summary>Reads the form, from its fields or the address.</summary>
    /// <param name="read">Gives a field's text, or null when it wasn't sent.</param>
    public static BudgetHoursInput From(Func<string, string?> read) => new(
        read("every") ?? string.Empty,
        [.. Enumerable.Range(1, PlanCalculator.MonthsInYear).Select(month => read(Field(month)))]);

    /// <summary>The hours of the months that can change, or what is wrong with them.</summary>
    /// <param name="firstOpenMonth">The first month that can change.</param>
    public (IReadOnlyDictionary<int, decimal>? Hours, FormErrors Errors) Validate(int firstOpenMonth)
    {
        FormErrors errors = FormErrors.None;
        Dictionary<int, decimal> hours = [];
        for (int month = firstOpenMonth; month <= PlanCalculator.MonthsInYear; month++)
        {
            if (BudgetHoursText.Read(Months[month - 1] ?? string.Empty) is { } read)
            {
                hours[month] = read;
            }
            else
            {
                errors.Add(Field(month), BudgetHoursText.Problem);
            }
        }

        return errors.IsValid ? (hours, errors) : (null, errors);
    }
}

/// <summary>
/// The hours that are paid in each month, on the payslip's page.
/// </summary>
/// <param name="Action">Where the form posts, or null when nothing can be changed.</param>
/// <param name="FillUrl">The address that gives the form again with one number in every open month.</param>
/// <param name="Every">The number for every month.</param>
/// <param name="Months">The twelve months.</param>
/// <param name="Note">Which open months the hours don't count in, or null.</param>
/// <param name="Errors">What is wrong with it.</param>
public sealed record BudgetHoursFormModel(
    string? Action,
    string FillUrl,
    string Every,
    IReadOnlyList<BudgetHoursMonth> Months,
    string? Note,
    FormErrors Errors)
{
    /// <summary>The id of the part that the form's answers replace.</summary>
    public const string RegionId = "hourly-hours";

    /// <summary>The form for a payslip.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="pay">The payslip's pay.</param>
    /// <param name="hourly">Its hourly rate and hours.</param>
    /// <param name="input">What it holds for the open months.</param>
    /// <param name="errors">What is wrong with it.</param>
    /// <param name="canChange">Whether the hours can be changed.</param>
    public static BudgetHoursFormModel For(
        int year, PayslipPayDto pay, PayslipHourlyDto hourly, BudgetHoursInput input, FormErrors errors, bool canChange = true)
    {
        string action = $"{BudgetHourlyFormModel.ActionUrl(year, pay.Payslip.Id)}/hours";
        int firstOpen = canChange && pay.FirstOpenMonth is { } open ? open : PlanCalculator.MonthsInYear + 1;
        int firstRate = hourly.Rates[0].Month;
        return new BudgetHoursFormModel(
            canChange ? action : null,
            $"{action}/fill",
            input.Every,
            [
                .. Enumerable.Range(1, PlanCalculator.MonthsInYear).Select(month => new BudgetHoursMonth(
                    CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(month),
                    BudgetHoursInput.Field(month),
                    month >= firstOpen ? input.Months[month - 1] ?? string.Empty : BudgetHoursText.Of(hourly.Hours[month - 1]),
                    month >= firstOpen))
            ],
            firstRate > (pay.FirstOpenMonth ?? firstRate)
                ? $"The rate counts from {BudgetPlanFormModel.MonthName(year, firstRate)}. Months before it keep what they plan, whatever their hours are."
                : null,
            errors);
    }
}

/// <summary>A month in the hours form.</summary>
/// <param name="Name">The month's name.</param>
/// <param name="Field">The name of its field.</param>
/// <param name="Hours">Its hours, as typed.</param>
/// <param name="IsOpen">Whether they can be changed.</param>
public sealed record BudgetHoursMonth(string Name, string Field, string Hours, bool IsOpen);

/// <summary>What the hourly rate's form sent, as typed.</summary>
/// <param name="Month">The month of the first rate: 0 to 12.</param>
/// <param name="Rate">The first rate.</param>
/// <param name="Hours">The hours of every month.</param>
/// <param name="Line">The line for the pay: an ID, "new", or empty while none is chosen.</param>
/// <param name="LineName">The name of a new line.</param>
public sealed record BudgetHourlyInput(string Month, string Rate, string Hours, string Line, string LineName)
{
    /// <summary>The value for a new line.</summary>
    public const string NewLine = "new";

    private const string DefaultLineName = "Hourly pay";

    /// <summary>The form before a rate is set up, with the payslip's only earning as the line.</summary>
    public static BudgetHourlyInput Blank(PayslipPayDto pay, int month) => new(
        month.ToString(CultureInfo.InvariantCulture),
        string.Empty,
        string.Empty,
        pay.Earnings switch
        {
            [] => NewLine,
            [var only] => only.Id.ToString(),
            _ => string.Empty
        },
        DefaultLineName);

    /// <summary>The form for the hourly rate a payslip has.</summary>
    public static BudgetHourlyInput For(PayslipHourlyDto hourly) =>
        new(string.Empty, string.Empty, string.Empty, hourly.Line.LineId.ToString(), DefaultLineName);

    /// <summary>Reads the form.</summary>
    public static BudgetHourlyInput From(IFormCollection form) => new(
        form["month"].ToString(),
        form["rate"].ToString(),
        form["hours"].ToString(),
        form["line"].ToString(),
        form["lineName"].ToString());

    /// <summary>What the form describes, or what is wrong with it.</summary>
    /// <param name="asksRate">Whether the form asks for the first rate and the hours.</param>
    public (SetUpHourlyRequest? Request, FormErrors Errors) Validate(bool asksRate)
    {
        FormErrors errors = FormErrors.None;
        HourlyRateDto? first = asksRate && BudgetTypePayKind.Rate.Read(Month, Rate, errors) is var (month, rate) ? new HourlyRateDto(month, rate) : null;
        decimal? hours = asksRate ? BudgetHoursText.Read(Hours) : null;
        if (asksRate && hours is null)
        {
            errors.Add("hours", BudgetHoursText.Problem);
        }

        Guid line = Guid.Empty;
        if (Line != NewLine && !Guid.TryParse(Line, out line))
        {
            errors.Add("line", "Choose the line for the pay.");
        }
        else if (Line == NewLine && string.IsNullOrWhiteSpace(LineName))
        {
            errors.Add("line", "Give the new line a name.");
        }

        return errors.IsValid
            ? (new SetUpHourlyRequest(Line == NewLine ? new PayLineRequest(null, LineName) : new PayLineRequest(line), first, hours), errors)
            : (null, errors);
    }
}

/// <summary>
/// The form that sets up a payslip's hourly rate, or chooses another line for its pay.
/// </summary>
/// <param name="Title">The panel's title.</param>
/// <param name="Action">Where the form posts.</param>
/// <param name="Months">The months the first rate can be from; empty when the payslip has a rate.</param>
/// <param name="Lines">The payslip's earnings, and a new line.</param>
/// <param name="Input">What it holds.</param>
/// <param name="Notice">What saving takes away.</param>
/// <param name="Errors">What is wrong with it.</param>
public sealed record BudgetHourlyFormModel(
    string Title,
    string Action,
    IReadOnlyList<MnlOption> Months,
    IReadOnlyList<MnlOption> Lines,
    BudgetHourlyInput Input,
    string Notice,
    FormErrors Errors)
{
    /// <summary>The address a payslip's hourly rate is posted to.</summary>
    public static string ActionUrl(int year, Guid payslipId) => $"{BudgetPayslipToolsModel.Url(year, payslipId)}/hourly";

    /// <summary>The address of the form.</summary>
    public static string FormUrl(int year, Guid payslipId) => $"{ActionUrl(year, payslipId)}/edit";

    /// <summary>The address a real rate is posted to.</summary>
    public static string RatesUrl(int year, Guid payslipId) => $"{ActionUrl(year, payslipId)}/rates";

    /// <summary>The form for a payslip.</summary>
    public static BudgetHourlyFormModel For(int year, PayslipPayDto pay, BudgetHourlyInput input, FormErrors errors)
    {
        string from = BudgetPlanFormModel.MonthName(year, pay.FirstOpenMonth ?? PlanCalculator.MonthsInYear);
        return new BudgetHourlyFormModel(
            pay.Hourly is null ? "Set up the hourly rate" : "Use another line",
            ActionUrl(year, pay.Payslip.Id),
            pay.Hourly is null ? BudgetPackageFormModel.MonthsOf(year) : [],
            [.. pay.Earnings.Select(line => new MnlOption(line.Id.ToString(), line.Name)), new MnlOption(BudgetHourlyInput.NewLine, "A new line")],
            input,
            $"From {from} on, the line you choose loses its typed amounts and percentage, because Menlo works it out. "
                + "Months before the first rate, and amounts set for only one month, stay."
                + (pay.Hourly is null ? "" : $" {pay.Hourly.Line.Name} keeps what it plans if you choose another line."),
            errors);
    }

    /// <summary>Puts a refusal at the field it is about.</summary>
    public static FormErrors ErrorsFor(BudgetError error) => error is InvalidHourlyPayError invalid
        ? FormErrors.None.Add(FieldOf(invalid.Part), invalid.Message)
        : FormErrors.None.AddForm(error.Message);

    private static string FieldOf(HourlyPayPart part) => part switch
    {
        HourlyPayPart.Month => "month",
        HourlyPayPart.Rate => "rate",
        HourlyPayPart.Line => "line",
        HourlyPayPart.Hours => "hours",
        _ => throw new ArgumentOutOfRangeException(nameof(part), part, "The form has no such part.")
    };
}
