using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;
using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The "As a percentage of another line" form: a rate and what it is a rate of. For a line that already follows
/// something, the form says what, with a button that clears it, and is filled in with its rate and base. A refresh
/// asks for the form again as the person types or chooses, and shows what the line would plan.
/// </summary>
/// <param name="Action">Where the form posts, and where its clear button sends a delete.</param>
/// <param name="RefreshUrl">Where the form asks for itself again, to show the preview.</param>
/// <param name="Current">What the line follows now, such as "10% of Net pay", or null when it follows nothing.</param>
/// <param name="ClearLabel">The clear button's accessible name.</param>
/// <param name="Rate">The rate, as typed.</param>
/// <param name="Base">What it is a rate of, as the form sends it: <c>payslip:</c> or <c>line:</c> and an ID, or empty.</param>
/// <param name="Options">What the line can follow: each payslip's gross, then the other lines by category.</param>
/// <param name="Preview">What the line would plan from what was typed, or null.</param>
/// <param name="Errors">What is wrong with the form.</param>
public sealed record BudgetAdjustPercentageFormModel(
    string Action,
    string RefreshUrl,
    string? Current,
    string ClearLabel,
    string Rate,
    string Base,
    IReadOnlyList<MnlOption> Options,
    string? Preview,
    FormErrors Errors)
{
    private const string LinePrefix = "line:";
    private const string PayslipPrefix = "payslip:";

    /// <summary>The address of the form.</summary>
    public static string FormUrl(int year, Guid lineId) => $"{BudgetAdjustPanelModel.Url(year, lineId)}/percentage";

    /// <summary>The form's value for a base.</summary>
    public static string KeyOf(Guid? lineId, Guid? payslipId) =>
        lineId is { } line ? LinePrefix + line.ToString("D") : payslipId is { } payslip ? PayslipPrefix + payslip.ToString("D") : string.Empty;

    /// <summary>Reads a base from the form: a line or a payslip's gross. Both are null when it is neither.</summary>
    public static (Guid? LineId, Guid? PayslipId) ParseKey(string? key)
    {
        if (key is not null && key.StartsWith(LinePrefix, StringComparison.Ordinal) && Guid.TryParse(key[LinePrefix.Length..], out Guid line))
        {
            return (line, null);
        }

        return key is not null && key.StartsWith(PayslipPrefix, StringComparison.Ordinal) && Guid.TryParse(key[PayslipPrefix.Length..], out Guid payslip)
            ? (null, payslip)
            : (null, null);
    }

    /// <summary>The form for a line, with what was typed and what was wrong with it.</summary>
    /// <param name="year">The budget's year.</param>
    /// <param name="line">The line, as the page shows it.</param>
    /// <param name="form">What the line can follow and what it would plan.</param>
    /// <param name="rate">The rate typed; the line's own when null.</param>
    /// <param name="base">The base chosen; the line's own when null.</param>
    /// <param name="errors">What was wrong with what was sent.</param>
    public static BudgetAdjustPercentageFormModel For(
        int year,
        PlanLineDto line,
        PercentageFormDto form,
        string? rate = null,
        string? @base = null,
        FormErrors? errors = null)
    {
        PercentageDto? current = line.Percentage;

        return new BudgetAdjustPercentageFormModel(
            FormUrl(year, line.Id),
            $"{FormUrl(year, line.Id)}?refresh=1",
            current is null ? null : BudgetPercentageText.Of(current),
            $"Clear the percentage on {line.Name}",
            rate ?? (current is null ? string.Empty : BudgetPercentageText.Rate(current.Rate)),
            @base ?? (current is null ? string.Empty : KeyOf(current.BaseLineId, current.BasePayslipId)),
            [.. form.Choices.Select(choice => new MnlOption(KeyOf(choice.BaseLineId, choice.BasePayslipId), choice.Label))],
            form.Preview is { } preview && rate is not null ? PreviewText(year, preview, rate) : null,
            errors ?? FormErrors.None);
    }

    // What it would plan, in the words the form uses everywhere else
    private static string PreviewText(int year, PercentagePreviewDto preview, string rate)
    {
        string month = new DateOnly(year, preview.Month, 1).ToString("MMMM", CultureInfo.InvariantCulture);
        string shown = MoneyFormat.TryParse(rate, out decimal value) ? BudgetPercentageText.Rate(value) : rate.Trim();
        return $"From {month} it plans {MoneyFormat.Rand(preview.Amount)} ({shown}% of {preview.BaseName}), and follows it each month.";
    }
}
