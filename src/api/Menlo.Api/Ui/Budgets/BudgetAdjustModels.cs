using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;
using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The panel a line's Adjust button opens: one action per kind of change to the line. Choosing one loads its small
/// form beneath the list. Later kinds of change add an action here.
/// </summary>
/// <param name="Title">The panel's heading: the line's name.</param>
/// <param name="Subtitle">What the panel is for.</param>
/// <param name="Actions">The kinds of change on offer.</param>
public sealed record BudgetAdjustPanelModel(string Title, string Subtitle, IReadOnlyList<BudgetAdjustAction> Actions)
{
    /// <summary>That the line follows inflation, or null when it doesn't.</summary>
    public string? Follows { get; init; }

    /// <summary>Where each amount year copy raised comes from, such as "January 2028: R 6 300.00, from R 6 000.00 and 5%
    /// inflation".</summary>
    public IReadOnlyList<string> Rises { get; init; } = [];

    /// <summary>The id of the element a chosen action's form loads into.</summary>
    public const string SlotId = "budget-adjust-slot";

    /// <summary>The selector of that element.</summary>
    public const string SlotSelector = "#" + SlotId;

    /// <summary>The address of a line's Adjust panel.</summary>
    public static string Url(int year, Guid lineId) => $"{BudgetLineFormModel.LineUrl(year, lineId)}/adjust";

    /// <summary>The panel for a line.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="line">The line.</param>
    /// <param name="canFollowInflation">Whether to offer following inflation, on a line that can.</param>
    public static BudgetAdjustPanelModel For(int year, PlanLineDto line, bool canFollowInflation) => Choices(year, line, canFollowInflation) with
    {
        Follows = line.Inflation?.Follows == true ? "Follows inflation: it goes up every January." : null,
        Rises =
        [
            .. (line.Inflation?.Rises ?? []).Select(rise =>
                $"{BudgetPlanFormModel.MonthName(year, rise.Month)}: {MoneyFormat.Rand(rise.Amount)}, from {MoneyFormat.Rand(rise.From)} and {MoneyFormat.Editable(rise.Percent)}% inflation")
        ]
    };

    private static BudgetAdjustPanelModel Choices(int year, PlanLineDto line, bool canFollowInflation)
    {
        BudgetAdjustAction[] inflation = canFollowInflation && line.Inflation?.CanFollow == true
            ? [new BudgetAdjustAction("Follows inflation", "inflation", BudgetAdjustInflationFormModel.FormUrl(year, line.Id))]
            : [];

        // Every line can have other payers; a rental unit carries a share of an expense, never of income
        BudgetAdjustAction[] whoPays =
        [
            new BudgetAdjustAction("Who pays from a month", "payers", BudgetAdjustPayersFormModel.FormUrl(year, line.Id)),
            new BudgetAdjustAction("Who pays once something happens", "triggered-payers", BudgetAdjustTriggeredPayersFormModel.FormUrl(year, line.Id))
        ];
        BudgetAdjustAction[] rental = line.Direction == LineDirection.Expense
            ?
            [
                new BudgetAdjustAction("Rental share from a month", "rental-share", BudgetAdjustRentalShareFormModel.FormUrl(year, line.Id)),
                new BudgetAdjustAction("Rental share once something happens", "triggered-rental-share", BudgetAdjustTriggeredRentalShareFormModel.FormUrl(year, line.Id))
            ]
            : [];

        // A tax worked out from a known tax, the cash and funds of a package, and the pay of an hourly rate, are changed on their payslip's page
        if (line.FollowsKnownTax || line.FollowsPackage || line.FollowsHourlyRate)
        {
            return new(
                line.Name,
                line.FollowsKnownTax
                    ? "Its tax is worked out from the last known tax, on its payslip's page. Choose what else to change."
                    : line.FollowsHourlyRate ? "It is worked out from the hourly rate and the hours, on its payslip's page. Choose what else to change."
                    : "It is worked out from the package, on its payslip's page. Choose what else to change.",
                [
                    new BudgetAdjustAction("Only in one month", "one-month", BudgetAdjustOneMonthFormModel.FormUrl(year, line.Id)),
                    .. whoPays,
                    .. rental
                ]);
        }

        // A percentage line's amount is worked out from its base: only its percentage, a month's override and who pays
        // change it. Typed amounts, yearly changes, seasonal variations and conditional changes go on the base
        if (line.Percentage is not null && line.LineType != LineType.Event)
        {
            return new(
                line.Name,
                "Its amount is worked out from what it follows. Choose how to change it.",
                [
                    new BudgetAdjustAction("Its percentage", "percentage", BudgetAdjustPercentageFormModel.FormUrl(year, line.Id)),
                    new BudgetAdjustAction("Only in one month", "one-month", BudgetAdjustOneMonthFormModel.FormUrl(year, line.Id)),
                    .. whoPays,
                    .. rental
                ]);
        }

        if (line.IsWorkedOutByHomeLoan)
        {
            return new(
                line.Name,
                "The home loan works out its amount. Choose how to change it.",
                [
                    new BudgetAdjustAction("Only in one month", "one-month", BudgetAdjustOneMonthFormModel.FormUrl(year, line.Id)),
                    .. whoPays,
                    .. rental
                ]);
        }

        return line.LineType == LineType.Event
            // An event line has no baseline to change: it has amounts in chosen months
            ? new(
                line.Name,
                "Choose how to change this line's plan.",
                [
                    new BudgetAdjustAction("Event amounts", "event-amounts", BudgetAdjustEventAmountsFormModel.FormUrl(year, line.Id)),
                    .. inflation,
                    .. whoPays,
                    .. rental
                ])
            : new(
                line.Name,
                "Choose how to change this line's plan.",
                [
                    new BudgetAdjustAction("From a month onwards", "from-month", BudgetAdjustFromFormModel.FormUrl(year, line.Id)),
                    new BudgetAdjustAction("Only in one month", "one-month", BudgetAdjustOneMonthFormModel.FormUrl(year, line.Id)),
                    new BudgetAdjustAction("Every year from a month", "yearly", BudgetAdjustYearlyFormModel.FormUrl(year, line.Id)),
                    .. inflation,
                    new BudgetAdjustAction("In the same months every year", "seasonal", BudgetAdjustSeasonalFormModel.FormUrl(year, line.Id)),
                    new BudgetAdjustAction("Once something happens", "conditional", BudgetAdjustConditionalFormModel.FormUrl(year, line.Id)),
                    new BudgetAdjustAction("As a percentage of another line", "percentage", BudgetAdjustPercentageFormModel.FormUrl(year, line.Id)),
                    .. whoPays,
                    .. rental
                ]);
    }
}

/// <summary>A kind of change on the Adjust menu.</summary>
/// <param name="Label">The button's text.</param>
/// <param name="Key">A short name for the action, used in test ids.</param>
/// <param name="Url">The address of the action's form.</param>
public sealed record BudgetAdjustAction(string Label, string Key, string Url);

/// <summary>
/// The "Follows inflation" form: whether year copy raises the line in January.
/// </summary>
/// <param name="Action">Where the form posts.</param>
/// <param name="Follows">Whether it is ticked.</param>
/// <param name="YearlyNote">What happens to the line's own yearly changes, or null when it has none.</param>
/// <param name="Error">Why it couldn't be saved, or null.</param>
public sealed record BudgetAdjustInflationFormModel(string Action, bool Follows, string? YearlyNote, string? Error)
{
    /// <summary>The address of the form.</summary>
    public static string FormUrl(int year, Guid lineId) => $"{BudgetAdjustPanelModel.Url(year, lineId)}/inflation";

    /// <summary>The form for a line, with what was ticked and what was wrong with it.</summary>
    public static BudgetAdjustInflationFormModel For(int year, PlanLineDto line, bool? follows = null, string? error = null) => new(
        FormUrl(year, line.Id),
        follows ?? line.Inflation?.Follows == true,
        line.YearlyChanges is { Count: > 0 }
            ? $"Its own yearly changes stay in {year.ToString(CultureInfo.InvariantCulture)} and don't carry to next year while it follows inflation."
            : null,
        error);
}

/// <summary>
/// The "From a month onwards" form: a dated change to one line alone, the amount it plans from a month to December.
/// </summary>
/// <param name="Action">Where the form posts.</param>
/// <param name="Months">The months it can start in: the current month to December.</param>
/// <param name="FromMonth">The month chosen, as the form sends it.</param>
/// <param name="Amount">The amount typed, or the line's planned amount in the first month offered.</param>
/// <param name="Message">Why there is nothing to save, or null.</param>
/// <param name="Errors">What is wrong with the form.</param>
public sealed record BudgetAdjustFromFormModel(
    string Action,
    IReadOnlyList<MnlOption> Months,
    string FromMonth,
    string Amount,
    string? Message,
    FormErrors Errors)
{
    /// <summary>The address of the form.</summary>
    public static string FormUrl(int year, Guid lineId) => $"{BudgetAdjustPanelModel.Url(year, lineId)}/from-month";

    /// <summary>The form for a line, with what was typed and what was wrong with it.</summary>
    public static BudgetAdjustFromFormModel For(
        int year,
        PlanLineDto line,
        DateOnly currentMonth,
        string? fromMonth = null,
        string? amount = null,
        FormErrors? errors = null)
    {
        int[] open = BudgetPlanFormModel.OpenMonths(year, currentMonth);
        string chosen = fromMonth is not null && open.Any(m => m.ToString(CultureInfo.InvariantCulture) == fromMonth)
            ? fromMonth
            : open.Length > 0 ? open[0].ToString(CultureInfo.InvariantCulture) : string.Empty;
        string text = amount ?? (open.Length > 0 ? line.Months[open[0] - 1].ToString("0.00", CultureInfo.InvariantCulture) : string.Empty);

        return new BudgetAdjustFromFormModel(
            FormUrl(year, line.Id),
            [.. open.Select(m => new MnlOption(m.ToString(CultureInfo.InvariantCulture), BudgetPlanFormModel.MonthName(year, m)))],
            chosen,
            text,
            open.Length == 0 ? $"Every month of {year.ToString(CultureInfo.InvariantCulture)} is frozen: its plan can no longer change." : null,
            errors ?? FormErrors.None);
    }
}

/// <summary>
/// The "Only in one month" form: an override of one month of one line, with the overrides the line already has, each
/// with the amount beneath it and a way to remove it.
/// </summary>
/// <param name="Action">Where the form posts.</param>
/// <param name="Months">The months it can override: the current month to December.</param>
/// <param name="Month">The month chosen, as the form sends it.</param>
/// <param name="Amount">The amount typed, or the line's planned amount in the first month offered.</param>
/// <param name="Message">Why there is nothing to save, or null.</param>
/// <param name="Errors">What is wrong with the form.</param>
/// <param name="Overrides">The line's overrides in months that can still change, earliest first.</param>
public sealed record BudgetAdjustOneMonthFormModel(
    string Action,
    IReadOnlyList<MnlOption> Months,
    string Month,
    string Amount,
    string? Message,
    FormErrors Errors,
    IReadOnlyList<BudgetAdjustOverride> Overrides)
{
    /// <summary>The address of the form.</summary>
    public static string FormUrl(int year, Guid lineId) => $"{BudgetAdjustPanelModel.Url(year, lineId)}/one-month";

    /// <summary>The address that removes the override on a month.</summary>
    public static string RemoveUrl(int year, Guid lineId, int month) =>
        $"{FormUrl(year, lineId)}/{month.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The form for a line, with what was typed and what was wrong with it.</summary>
    public static BudgetAdjustOneMonthFormModel For(
        int year,
        PlanLineDto line,
        DateOnly currentMonth,
        string? month = null,
        string? amount = null,
        FormErrors? errors = null)
    {
        int[] open = BudgetPlanFormModel.OpenMonths(year, currentMonth);
        string chosen = month is not null && open.Any(m => m.ToString(CultureInfo.InvariantCulture) == month)
            ? month
            : open.Length > 0 ? open[0].ToString(CultureInfo.InvariantCulture) : string.Empty;
        string text = amount ?? (open.Length > 0 ? line.Months[open[0] - 1].ToString("0.00", CultureInfo.InvariantCulture) : string.Empty);

        return new BudgetAdjustOneMonthFormModel(
            FormUrl(year, line.Id),
            [.. open.Select(m => new MnlOption(m.ToString(CultureInfo.InvariantCulture), BudgetPlanFormModel.MonthName(year, m)))],
            chosen,
            text,
            open.Length == 0 ? $"Every month of {year.ToString(CultureInfo.InvariantCulture)} is frozen: its plan can no longer change." : null,
            errors ?? FormErrors.None,
            [
                .. open
                    .Select(m => (Month: m, Layer: line.MonthLayers?.FirstOrDefault(l => l.Month == m)))
                    .Where(x => x.Layer?.CalculatedAmount is not null)
                    .Select(x =>
                    {
                        bool inProposal = BudgetAdjustRemoval.IsInProposal(line, new RemovedChangeDto(ProposalChangeKind.Override, x.Month));
                        return new BudgetAdjustOverride(
                            BudgetPlanFormModel.MonthName(year, x.Month),
                            MoneyFormat.Rand(line.Months[x.Month - 1]),
                            MoneyFormat.Rand(x.Layer!.CalculatedAmount!.Value),
                            RemoveUrl(year, line.Id, x.Month),
                            BudgetAdjustRemoval.Label($"the override on {BudgetPlanFormModel.MonthName(year, x.Month)}", inProposal),
                            inProposal);
                    })
            ]);
    }
}

/// <summary>An override a line already has, shown in the "Only in one month" form.</summary>
/// <param name="MonthName">The month, such as "September 2026".</param>
/// <param name="Amount">What the month plans, such as "2 500.00".</param>
/// <param name="Calculated">What it would plan without the override, such as "2 200.00".</param>
/// <param name="RemoveUrl">The address that removes the override.</param>
/// <param name="RemoveLabel">The remove button's accessible name.</param>
/// <param name="InProposal">Whether only the proposal being worked on has it.</param>
public sealed record BudgetAdjustOverride(string MonthName, string Amount, string Calculated, string RemoveUrl, string RemoveLabel, bool InProposal);

/// <summary>
/// The changes an Adjust form lists with a button that removes them: which are only in the proposal being worked on,
/// whose button takes them out of it, and how the button is named.
/// </summary>
public static class BudgetAdjustRemoval
{
    /// <summary>Whether only the proposal being worked on has the change, and not the plan.</summary>
    public static bool IsInProposal(PlanLineDto line, RemovedChangeDto change) =>
        line.ProposalId is not null || line.Stored?.Has(change) == false;

    /// <summary>The remove button's accessible name, such as "Remove the yearly change from July 2026".</summary>
    public static string Label(string change, bool inProposal) =>
        inProposal ? $"Take {change} out of the proposal" : $"Remove {change}";
}

/// <summary>
/// The "Event amounts" form of an event line: the amount it plans in a month, with the amounts it already has and a way
/// to remove each. Months without an amount plan R0.
/// </summary>
/// <param name="Action">Where the form posts.</param>
/// <param name="Months">The months it can set: the current month to December.</param>
/// <param name="Month">The month chosen, as the form sends it.</param>
/// <param name="Amount">The amount typed.</param>
/// <param name="Message">Why there is nothing to save, or null.</param>
/// <param name="Errors">What is wrong with the form.</param>
/// <param name="Amounts">The line's event amounts in months that can still change, earliest first.</param>
public sealed record BudgetAdjustEventAmountsFormModel(
    string Action,
    IReadOnlyList<MnlOption> Months,
    string Month,
    string Amount,
    string? Message,
    FormErrors Errors,
    IReadOnlyList<BudgetAdjustEventAmount> Amounts)
{
    /// <summary>The address of the form.</summary>
    public static string FormUrl(int year, Guid lineId) => $"{BudgetAdjustPanelModel.Url(year, lineId)}/event-amounts";

    /// <summary>The address that removes the amount in a month.</summary>
    public static string RemoveUrl(int year, Guid lineId, int month) =>
        $"{FormUrl(year, lineId)}/{month.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The form for an event line, with what was typed and what was wrong with it.</summary>
    public static BudgetAdjustEventAmountsFormModel For(
        int year,
        PlanLineDto line,
        DateOnly currentMonth,
        string? month = null,
        string? amount = null,
        FormErrors? errors = null)
    {
        int[] open = BudgetPlanFormModel.OpenMonths(year, currentMonth);
        string chosen = month is not null && open.Any(m => m.ToString(CultureInfo.InvariantCulture) == month)
            ? month
            : open.Length > 0 ? open[0].ToString(CultureInfo.InvariantCulture) : string.Empty;

        return new BudgetAdjustEventAmountsFormModel(
            FormUrl(year, line.Id),
            [.. open.Select(m => new MnlOption(m.ToString(CultureInfo.InvariantCulture), BudgetPlanFormModel.MonthName(year, m)))],
            chosen,
            amount ?? string.Empty,
            open.Length == 0 ? $"Every month of {year.ToString(CultureInfo.InvariantCulture)} is frozen: its plan can no longer change." : null,
            errors ?? FormErrors.None,
            [
                .. open
                    .Where(m => line.MonthLayers?.FirstOrDefault(l => l.Month == m)?.Layers.Contains("Event") == true)
                    .Select(m =>
                    {
                        bool inProposal = BudgetAdjustRemoval.IsInProposal(line, new RemovedChangeDto(ProposalChangeKind.EventAmount, m));
                        return new BudgetAdjustEventAmount(
                            BudgetPlanFormModel.MonthName(year, m),
                            MoneyFormat.Rand(line.Months[m - 1]),
                            RemoveUrl(year, line.Id, m),
                            BudgetAdjustRemoval.Label($"the event amount in {BudgetPlanFormModel.MonthName(year, m)}", inProposal),
                            inProposal);
                    })
            ]);
    }
}

/// <summary>An amount an event line already has, shown in the "Event amounts" form.</summary>
/// <param name="MonthName">The month, such as "September 2026".</param>
/// <param name="Amount">What the month plans, such as "2 500.00".</param>
/// <param name="RemoveUrl">The address that removes the amount.</param>
/// <param name="RemoveLabel">The remove button's accessible name.</param>
/// <param name="InProposal">Whether only the proposal being worked on has it.</param>
public sealed record BudgetAdjustEventAmount(string MonthName, string Amount, string RemoveUrl, string RemoveLabel, bool InProposal);

/// <summary>
/// The "Every year from a month" form: a yearly change to one line, a percentage or an amount from a month onwards,
/// with the yearly changes the line already has and a way to remove each.
/// </summary>
/// <param name="Action">Where the form posts.</param>
/// <param name="Months">The months it can start in: the current month to December.</param>
/// <param name="FromMonth">The month chosen, as the form sends it.</param>
/// <param name="Kinds">The two ways to give the change: a percentage or an amount.</param>
/// <param name="Kind">The way chosen, <c>percent</c> or <c>amount</c>.</param>
/// <param name="Value">What was typed: the percentage or the amount.</param>
/// <param name="Message">Why there is nothing to save, or null.</param>
/// <param name="Errors">What is wrong with the form.</param>
/// <param name="Changes">The line's yearly changes, earliest month first.</param>
/// <param name="InflationNote">That saving stops the line following inflation, or null when it doesn't follow.</param>
public sealed record BudgetAdjustYearlyFormModel(
    string Action,
    IReadOnlyList<MnlOption> Months,
    string FromMonth,
    IReadOnlyList<MnlOption> Kinds,
    string Kind,
    string Value,
    string? Message,
    FormErrors Errors,
    IReadOnlyList<BudgetAdjustYearlyChange> Changes,
    string? InflationNote)
{
    /// <summary>The form value of a percentage.</summary>
    public const string Percent = BudgetAdjustRate.Percent;

    /// <summary>The form value of an amount.</summary>
    public const string Amount = BudgetAdjustRate.Amount;

    /// <summary>The address of the form.</summary>
    public static string FormUrl(int year, Guid lineId) => $"{BudgetAdjustPanelModel.Url(year, lineId)}/yearly";

    /// <summary>The address that removes a yearly change.</summary>
    public static string RemoveUrl(int year, Guid lineId, Guid changeId) => $"{FormUrl(year, lineId)}/{changeId}";

    /// <summary>The form for a line, with what was typed and what was wrong with it.</summary>
    public static BudgetAdjustYearlyFormModel For(
        int year,
        PlanLineDto line,
        DateOnly currentMonth,
        string? fromMonth = null,
        string? kind = null,
        string? value = null,
        FormErrors? errors = null)
    {
        int[] open = BudgetPlanFormModel.OpenMonths(year, currentMonth);
        string chosen = fromMonth is not null && open.Any(m => m.ToString(CultureInfo.InvariantCulture) == fromMonth)
            ? fromMonth
            : open.Length > 0 ? open[0].ToString(CultureInfo.InvariantCulture) : string.Empty;

        return new BudgetAdjustYearlyFormModel(
            FormUrl(year, line.Id),
            [.. open.Select(m => new MnlOption(m.ToString(CultureInfo.InvariantCulture), BudgetPlanFormModel.MonthName(year, m)))],
            chosen,
            BudgetAdjustRate.Kinds,
            BudgetAdjustRate.KindOrDefault(kind),
            value ?? string.Empty,
            open.Length == 0 ? $"Every month of {year.ToString(CultureInfo.InvariantCulture)} is frozen: its plan can no longer change." : null,
            errors ?? FormErrors.None,
            [
                .. (line.YearlyChanges ?? [])
                    .OrderBy(c => c.FromMonth)
                    .Select(c =>
                    {
                        string rate = BudgetAdjustRate.Format(c.Percent, c.Amount);
                        string month = BudgetPlanFormModel.MonthName(year, c.FromMonth);
                        bool inProposal = BudgetAdjustRemoval.IsInProposal(line, new RemovedChangeDto(ProposalChangeKind.YearlyChange, Id: c.Id));
                        return new BudgetAdjustYearlyChange(
                            month,
                            rate,
                            RemoveUrl(year, line.Id, c.Id),
                            BudgetAdjustRemoval.Label($"the yearly change from {month}", inProposal),
                            inProposal);
                    })
            ],
            line.Inflation?.Follows == true
                ? "This line follows inflation. With a yearly change it stops following it, from next year."
                : null);
    }
}

/// <summary>A yearly change a line already has, shown in the "Every year from a month" form.</summary>
/// <param name="MonthName">The month it starts in, such as "September 2026".</param>
/// <param name="Rate">The change, such as "+10%" or "−R 150.00".</param>
/// <param name="RemoveUrl">The address that removes the change.</param>
/// <param name="RemoveLabel">The remove button's accessible name.</param>
/// <param name="InProposal">Whether only the proposal being worked on has it.</param>
public sealed record BudgetAdjustYearlyChange(string MonthName, string Rate, string RemoveUrl, string RemoveLabel, bool InProposal);

/// <summary>
/// The rise or fall shared by the yearly change and seasonal variation forms: a percentage or an amount, how it is
/// read from the form and how it is shown.
/// </summary>
public static class BudgetAdjustRate
{
    /// <summary>The form value of a percentage.</summary>
    public const string Percent = "percent";

    /// <summary>The form value of an amount.</summary>
    public const string Amount = "amount";

    /// <summary>The two ways to give the change.</summary>
    public static IReadOnlyList<MnlOption> Kinds { get; } =
        [new MnlOption(Percent, "Percentage (%)"), new MnlOption(Amount, "Amount (rand)")];

    /// <summary>The way chosen, or a percentage when it is neither.</summary>
    public static string KindOrDefault(string? kind) => kind == Amount ? Amount : Percent;

    /// <summary>A change as the forms list it, such as "+10%" or "−R 150.00".</summary>
    public static string Format(decimal? percent, decimal? amount) =>
        percent is { } rate
            ? $"{Sign(rate)}{MoneyFormat.Editable(rate)}%"
            : $"{Sign(amount ?? 0m)}{MoneyFormat.Rand(amount ?? 0m)}";

    /// <summary>
    /// Reads the kind and value of a change, adding what is wrong with them to <paramref name="errors"/>: a kind that
    /// is neither, a value that isn't a number, or a percentage below -100.
    /// </summary>
    /// <returns>The percentage or the amount, whichever the kind names; both null when the kind or value is wrong.</returns>
    public static (decimal? Percent, decimal? Amount, FormErrors Errors) Parse(string kind, string valueText, FormErrors errors)
    {
        bool isPercent = kind == Percent;
        bool kindOk = isPercent || kind == Amount;
        if (!kindOk)
        {
            errors = errors.Add("kind", "Choose whether the change is a percentage or an amount.");
        }

        if (!MoneyFormat.TryParse(valueText, out decimal value))
        {
            return (null, null, errors.Add(
                "value",
                isPercent ? "Enter a percentage, such as 10 or -5." : "Enter an amount in rand, such as 150.00 or -150.00."));
        }

        if (isPercent && value < -100m)
        {
            return (null, null, errors.Add("value", "A percentage can't be below -100: the line can't go below zero."));
        }

        return kindOk ? (isPercent ? value : null, isPercent ? null : value, errors) : (null, null, errors);
    }

    private static string Sign(decimal value) => value > 0 ? "+" : string.Empty;
}

/// <summary>
/// The "In the same months every year" form: a seasonal variation on one line, a percentage or an amount in chosen
/// months only, with the variations the line already has and a way to remove each.
/// </summary>
/// <param name="Action">Where the form posts.</param>
/// <param name="Months">The twelve months, each with whether it is chosen.</param>
/// <param name="MonthsHint">What the months mean, including which keep their amounts this year.</param>
/// <param name="Kinds">The two ways to give the change: a percentage or an amount.</param>
/// <param name="Kind">The way chosen, <c>percent</c> or <c>amount</c>.</param>
/// <param name="Value">What was typed: the percentage or the amount.</param>
/// <param name="Message">Why there is nothing to save, or null.</param>
/// <param name="Errors">What is wrong with the form.</param>
/// <param name="Variations">The line's seasonal variations, earliest month first.</param>
public sealed record BudgetAdjustSeasonalFormModel(
    string Action,
    IReadOnlyList<BudgetAdjustSeasonalMonth> Months,
    string MonthsHint,
    IReadOnlyList<MnlOption> Kinds,
    string Kind,
    string Value,
    string? Message,
    FormErrors Errors,
    IReadOnlyList<BudgetAdjustSeasonalVariation> Variations)
{
    /// <summary>The address of the form.</summary>
    public static string FormUrl(int year, Guid lineId) => $"{BudgetAdjustPanelModel.Url(year, lineId)}/seasonal";

    /// <summary>The address that removes a seasonal variation.</summary>
    public static string RemoveUrl(int year, Guid lineId, Guid variationId) => $"{FormUrl(year, lineId)}/{variationId}";

    /// <summary>The months of a variation as a sentence names them, such as "June, July and August".</summary>
    public static string MonthList(IEnumerable<int> months)
    {
        string[] names = [.. months.Order().Select(MonthName)];
        return names.Length switch
        {
            0 => string.Empty,
            1 => names[0],
            _ => $"{string.Join(", ", names[..^1])} and {names[^1]}"
        };
    }

    /// <summary>The form for a line, with what was ticked and typed and what was wrong with it.</summary>
    public static BudgetAdjustSeasonalFormModel For(
        int year,
        PlanLineDto line,
        DateOnly currentMonth,
        IReadOnlyCollection<string>? months = null,
        string? kind = null,
        string? value = null,
        FormErrors? errors = null)
    {
        int[] open = BudgetPlanFormModel.OpenMonths(year, currentMonth);
        string hint = open.Length is > 0 and < 12
            ? $"Other months keep their baseline. Months before {MonthName(open[0])} keep their amounts this year and take the variation from next year."
            : "Other months keep their baseline.";

        return new BudgetAdjustSeasonalFormModel(
            FormUrl(year, line.Id),
            [
                .. Enumerable.Range(1, 12).Select(m =>
                {
                    string number = m.ToString(CultureInfo.InvariantCulture);
                    return new BudgetAdjustSeasonalMonth(number, MonthName(m), months?.Contains(number) == true);
                })
            ],
            hint,
            BudgetAdjustRate.Kinds,
            BudgetAdjustRate.KindOrDefault(kind),
            value ?? string.Empty,
            open.Length == 0 ? $"Every month of {year.ToString(CultureInfo.InvariantCulture)} is frozen: its plan can no longer change." : null,
            errors ?? FormErrors.None,
            [
                .. (line.SeasonalVariations ?? [])
                    .OrderBy(v => v.Months.Min())
                    .Select(v =>
                    {
                        string named = MonthList(v.Months);
                        bool inProposal = BudgetAdjustRemoval.IsInProposal(line, new RemovedChangeDto(ProposalChangeKind.SeasonalVariation, Id: v.Id));
                        return new BudgetAdjustSeasonalVariation(
                            named,
                            BudgetAdjustRate.Format(v.Percent, v.Amount),
                            RemoveUrl(year, line.Id, v.Id),
                            BudgetAdjustRemoval.Label($"the seasonal variation in {named}", inProposal),
                            inProposal);
                    })
            ]);
    }

    private static string MonthName(int month) => CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(month);
}

/// <summary>A month on the "In the same months every year" form.</summary>
/// <param name="Value">The month's number, as the form sends it.</param>
/// <param name="Label">The month's name, such as "June".</param>
/// <param name="Checked">Whether it is chosen.</param>
public sealed record BudgetAdjustSeasonalMonth(string Value, string Label, bool Checked);

/// <summary>A seasonal variation a line already has, shown in the "In the same months every year" form.</summary>
/// <param name="MonthNames">The months it shapes, such as "June, July and August".</param>
/// <param name="Rate">The change, such as "+25%" or "-200.00".</param>
/// <param name="RemoveUrl">The address that removes the variation.</param>
/// <param name="RemoveLabel">The remove button's accessible name.</param>
/// <param name="InProposal">Whether only the proposal being worked on has it.</param>
public sealed record BudgetAdjustSeasonalVariation(string MonthNames, string Rate, string RemoveUrl, string RemoveLabel, bool InProposal);

/// <summary>
/// The "Once something happens" form: a conditional change to one line, a percentage or an amount that starts in the
/// month a trigger is expected. The trigger is picked from the year's triggers or added in the same form. It lists the
/// changes the line already has, with a way to remove each.
/// </summary>
/// <param name="Action">Where the form posts.</param>
/// <param name="Choice">What has to happen: a trigger, or a new one.</param>
/// <param name="Kinds">The two ways to give the change: a percentage or an amount.</param>
/// <param name="Kind">The way chosen, <c>percent</c> or <c>amount</c>.</param>
/// <param name="Value">What was typed: the percentage or the amount.</param>
/// <param name="Message">Why there is nothing to save, or null.</param>
/// <param name="Errors">What is wrong with the form.</param>
/// <param name="Changes">The line's conditional changes, earliest trigger month first.</param>
public sealed record BudgetAdjustConditionalFormModel(
    string Action,
    BudgetAdjustTriggerChoice Choice,
    IReadOnlyList<MnlOption> Kinds,
    string Kind,
    string Value,
    string? Message,
    FormErrors Errors,
    IReadOnlyList<BudgetAdjustTriggeredChange> Changes)
{
    /// <summary>The address of the form.</summary>
    public static string FormUrl(int year, Guid lineId) => $"{BudgetAdjustPanelModel.Url(year, lineId)}/conditional";

    /// <summary>The address that removes a conditional change.</summary>
    public static string RemoveUrl(int year, Guid lineId, Guid changeId) => $"{FormUrl(year, lineId)}/{changeId}";

    /// <summary>The form for a line, with what was typed and what was wrong with it.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="line">The line.</param>
    /// <param name="triggers">The year's triggers, earliest month first.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <param name="trigger">What was picked, as the form sent it.</param>
    /// <param name="newName">The name typed for a new trigger.</param>
    /// <param name="newMonth">The month chosen for a new trigger, as the form sent it.</param>
    /// <param name="kind">The way chosen.</param>
    /// <param name="value">What was typed.</param>
    /// <param name="errors">What was wrong with the form.</param>
    public static BudgetAdjustConditionalFormModel For(
        int year,
        PlanLineDto line,
        IReadOnlyList<TriggerDto> triggers,
        DateOnly currentMonth,
        string? trigger = null,
        string? newName = null,
        string? newMonth = null,
        string? kind = null,
        string? value = null,
        FormErrors? errors = null)
    {
        BudgetAdjustTriggerChoice choice = BudgetAdjustTriggerChoice.For(year, triggers, currentMonth, trigger, newName, newMonth);

        return new BudgetAdjustConditionalFormModel(
            FormUrl(year, line.Id),
            choice,
            BudgetAdjustRate.Kinds,
            BudgetAdjustRate.KindOrDefault(kind),
            value ?? string.Empty,
            choice.Months.Count == 0 ? $"Every month of {year.ToString(CultureInfo.InvariantCulture)} is frozen: its plan can no longer change." : null,
            errors ?? FormErrors.None,
            [
                .. (line.ConditionalChanges ?? [])
                    .Select(c => BudgetAdjustTriggeredChange.For(
                        year,
                        line,
                        triggers,
                        c.TriggerId,
                        BudgetAdjustRate.Format(c.Percent, c.Amount),
                        name => $"the change that follows {name}",
                        RemoveUrl(year, line.Id, c.Id),
                        new RemovedChangeDto(ProposalChangeKind.ConditionalChange, Id: c.Id)))
            ]);
    }
}

/// <summary>
/// The "Who pays from a month" form: the payers of one line and their shares from a month to December. Earlier months
/// keep who paid then, and no planned amount changes.
/// </summary>
/// <param name="Action">Where the form posts.</param>
/// <param name="Months">The months it can start in: the current month to December.</param>
/// <param name="FromMonth">The month chosen, as the form sends it.</param>
/// <param name="Split">The payer rows: the split in effect in the first month offered, or what was typed.</param>
/// <param name="Message">Why there is nothing to save, or null.</param>
/// <param name="Errors">What is wrong with the form.</param>
public sealed record BudgetAdjustPayersFormModel(
    string Action,
    IReadOnlyList<MnlOption> Months,
    string FromMonth,
    BudgetAdjustSplit Split,
    string? Message,
    FormErrors Errors)
{
    /// <summary>The address of the form.</summary>
    public static string FormUrl(int year, Guid lineId) => $"{BudgetAdjustPanelModel.Url(year, lineId)}/payers";

    /// <summary>The form for a line, with what was typed and what was wrong with it.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="line">The line as the page shows it, previewed with the proposal being worked on.</param>
    /// <param name="stored">The line as stored, or null for a line new in the proposal.</param>
    /// <param name="members">The members who can pay.</param>
    /// <param name="currentMonth">The current month.</param>
    /// <param name="fromMonth">The month chosen, or null for the first that can change.</param>
    /// <param name="rows">The payer rows typed, or null for the split in effect.</param>
    /// <param name="errors">What is wrong with the form.</param>
    public static BudgetAdjustPayersFormModel For(
        int year,
        PlanLineDto line,
        LineDto? stored,
        IReadOnlyList<MemberDto> members,
        DateOnly currentMonth,
        string? fromMonth = null,
        IReadOnlyList<BudgetLinePayerInput>? rows = null,
        FormErrors? errors = null)
    {
        int[] open = BudgetPlanFormModel.OpenMonths(year, currentMonth);
        string chosen = fromMonth is not null && open.Any(m => m.ToString(CultureInfo.InvariantCulture) == fromMonth)
            ? fromMonth
            : open.Length > 0 ? open[0].ToString(CultureInfo.InvariantCulture) : string.Empty;

        return new BudgetAdjustPayersFormModel(
            FormUrl(year, line.Id),
            [.. open.Select(m => new MnlOption(m.ToString(CultureInfo.InvariantCulture), BudgetPlanFormModel.MonthName(year, m)))],
            chosen,
            new BudgetAdjustSplit([.. members.Select(m => new MnlOption(m.Id.ToString(), m.DisplayName))], rows ?? BudgetAdjustSplit.InEffect(line, stored, open.Length > 0 ? open[0] : 1)),
            open.Length == 0 ? $"Every month of {year.ToString(CultureInfo.InvariantCulture)} is frozen: who pays can no longer change." : null,
            errors ?? FormErrors.None);
    }
}

/// <summary>
/// The "Rental share from a month" form: the percentage of an expense line that a rental unit carries from a month to
/// December. Earlier months keep the share they had, and no planned amount changes. A share of 0 ends it.
/// </summary>
/// <param name="Action">Where the form posts.</param>
/// <param name="Months">The months it can start in: the current month to December.</param>
/// <param name="FromMonth">The month chosen, as the form sends it.</param>
/// <param name="Units">The household's rental units.</param>
/// <param name="UnitId">The rental unit chosen, as the form sends it.</param>
/// <param name="Percent">The percentage typed, or the unit's share in the first month offered.</param>
/// <param name="Message">Why there is nothing to save, or null.</param>
/// <param name="Errors">What is wrong with the form.</param>
public sealed record BudgetAdjustRentalShareFormModel(
    string Action,
    IReadOnlyList<MnlOption> Months,
    string FromMonth,
    IReadOnlyList<MnlOption> Units,
    string UnitId,
    string Percent,
    string? Message,
    FormErrors Errors)
{
    /// <summary>The address of the form.</summary>
    public static string FormUrl(int year, Guid lineId) => $"{BudgetAdjustPanelModel.Url(year, lineId)}/rental-share";

    /// <summary>The form for a line, with what was typed and what was wrong with it.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="line">The line as the page shows it, previewed with the proposal being worked on.</param>
    /// <param name="stored">The line as stored, or null for a line new in the proposal.</param>
    /// <param name="units">The household's rental units.</param>
    /// <param name="currentMonth">The current month.</param>
    /// <param name="fromMonth">The month chosen, or null for the first that can change.</param>
    /// <param name="unitId">The rental unit chosen, or null for the first.</param>
    /// <param name="percent">The percentage typed, or null for the unit's share in effect.</param>
    /// <param name="errors">What is wrong with the form.</param>
    public static BudgetAdjustRentalShareFormModel For(
        int year,
        PlanLineDto line,
        LineDto? stored,
        IReadOnlyList<RentalUnitDto> units,
        DateOnly currentMonth,
        string? fromMonth = null,
        string? unitId = null,
        string? percent = null,
        FormErrors? errors = null)
    {
        int[] open = BudgetPlanFormModel.OpenMonths(year, currentMonth);
        string chosenMonth = fromMonth is not null && open.Any(m => m.ToString(CultureInfo.InvariantCulture) == fromMonth)
            ? fromMonth
            : open.Length > 0 ? open[0].ToString(CultureInfo.InvariantCulture) : string.Empty;
        string chosenUnit = unitId is not null && units.Any(u => u.Id.ToString() == unitId)
            ? unitId
            : units.Count > 0 ? units[0].Id.ToString() : string.Empty;

        // Untouched, the form shows the share the first unit carries in the first month offered
        string shown = percent ?? (open.Length > 0 && Guid.TryParse(chosenUnit, out Guid unit)
            ? InEffect(line, stored, unit, open[0]).ToString(CultureInfo.InvariantCulture)
            : "0");

        string? message = units.Count == 0
            ? "Add a rental unit in the Year tools first."
            : open.Length == 0 ? $"Every month of {year.ToString(CultureInfo.InvariantCulture)} is frozen: a rental share can no longer change." : null;

        return new BudgetAdjustRentalShareFormModel(
            FormUrl(year, line.Id),
            [.. open.Select(m => new MnlOption(m.ToString(CultureInfo.InvariantCulture), BudgetPlanFormModel.MonthName(year, m)))],
            chosenMonth,
            [.. units.Select(u => new MnlOption(u.Id.ToString(), u.Name))],
            chosenUnit,
            shown,
            message,
            errors ?? FormErrors.None);
    }

    // The unit's share in a month: the previewed one when a proposal changes the line's shares, else the latest of its
    // stored shares starting in or before the month, else 0
    private static decimal InEffect(PlanLineDto line, LineDto? stored, Guid unitId, int month) =>
        line.RentalShares?.FirstOrDefault(m => m.Month == month) is { } previewed
            ? previewed.Shares.FirstOrDefault(s => s.RentalUnitId == unitId)?.Percent ?? 0
            : stored?.RentalShares?.Where(s => s.RentalUnitId == unitId && s.FromMonth <= month).MaxBy(s => s.FromMonth)?.Percent ?? 0;
}
