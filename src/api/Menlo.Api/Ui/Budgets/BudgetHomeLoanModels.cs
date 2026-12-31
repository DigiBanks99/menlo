using Menlo.Api.Budget;
using Menlo.Api.Ui.Settings;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;
using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The home loan's page: the loan, the form that sets one up, or why there is neither.
/// </summary>
/// <param name="Budget">The name of the budget it is in, such as "2027 budget".</param>
/// <param name="BackUrl">The address of the budget page.</param>
/// <param name="Loan">The loan, or null when there is none.</param>
/// <param name="Form">The setup form, or null when it can't be set up here.</param>
/// <param name="Empty">Why there is neither a loan nor a form, or null.</param>
public sealed record BudgetHomeLoanPageModel(
    string Budget,
    string BackUrl,
    BudgetHomeLoanView? Loan,
    BudgetHomeLoanFormModel? Form,
    string? Empty)
{
    /// <summary>The page for a year.</summary>
    /// <param name="page">The loan, or what is needed to set one up.</param>
    /// <param name="canEdit">Whether the member may change the budget.</param>
    /// <param name="me">The member using the page, who the new lines start out for.</param>
    public static BudgetHomeLoanPageModel For(HomeLoanPageDto page, bool canEdit, Guid? me)
    {
        string budget = $"{page.Year.ToString(CultureInfo.InvariantCulture)} budget";
        string? empty = page.Setup switch
        {
            null => null,
            _ when !canEdit => $"The {budget} has no home loan.",
            { Problem: { } problem } => problem,
            _ => null
        };

        return new BudgetHomeLoanPageModel(
            budget,
            new BudgetQuery(page.Year).Url(),
            page.Loan is { } loan ? BudgetHomeLoanView.For(page.Year, loan, canEdit) : null,
            page.Setup is { } setup && empty is null ? BudgetHomeLoanFormModel.For(page.Year, setup, BudgetHomeLoanInput.Blank(setup, me), FormErrors.None) : null,
            empty);
    }
}

/// <summary>
/// The home loan as its page shows it.
/// </summary>
/// <param name="Figures">What is owed, the rate, the repayment and the months left.</param>
/// <param name="Months">The months of the year.</param>
/// <param name="Note">What to know when the year has no months to show, or the loan is paid off; otherwise null.</param>
/// <param name="RateMissing">What to know when Settings has no interest rate any more, otherwise null.</param>
/// <param name="RemoveUrl">The address that removes it, or null for a member who can't change the budget.</param>
public sealed record BudgetHomeLoanView(
    IReadOnlyList<MnlFigure> Figures,
    IReadOnlyList<BudgetHomeLoanMonth> Months,
    string? Note,
    string? RateMissing,
    string? RemoveUrl)
{
    /// <summary>What the browser asks before the loan is removed.</summary>
    public const string RemoveConfirm = "Remove the home loan? Its lines stay, and the interest and capital keep what they plan as typed amounts.";

    /// <summary>The view of a loan.</summary>
    public static BudgetHomeLoanView For(int year, HomeLoanDto loan, bool canEdit)
    {
        bool paidOff = loan.Owed == 0m;
        List<MnlFigure> figures =
        [
            new($"You owe, at the end of {Month(loan.OwedAtEndOf)}", MoneyFormat.WholeRand(loan.Owed)),
            new($"{(loan.RateInSettings ? "Interest rate" : "Last interest rate")}, since {GlobalVariablePresentation.Date(loan.RateFrom)}", BudgetHomeLoanFormModel.Percentage(loan.Rate))
        ];
        if (!paidOff && loan is { Repayment: { } repayment, RepaymentMonth: { } repaymentMonth })
        {
            figures.Add(new($"Repayment in {Month(repaymentMonth)}", MoneyFormat.WholeRand(repayment)));
        }

        if (!paidOff)
        {
            figures.Add(new(
                $"Until {Month(loan.LastMonth)}",
                loan.MonthsLeft == 1 ? "1 month left" : $"{loan.MonthsLeft.ToString(CultureInfo.InvariantCulture)} months left"));
        }

        return new BudgetHomeLoanView(
            figures,
            [
                .. loan.Months.Select(month => new BudgetHomeLoanMonth(
                    month.Month.ToString("MMMM", CultureInfo.InvariantCulture),
                    MoneyFormat.WholeRand(month.Interest),
                    MoneyFormat.WholeRand(month.Capital),
                    MoneyFormat.WholeRand(month.OwedAtEnd)))
            ],
            paidOff ? "The home loan is paid off."
                : loan.Months.Count == 0 ? $"The home loan is planned from {Month(loan.OwedAtEndOf.AddMonths(1))}, after this budget's last month."
                : null,
            loan.RateInSettings ? null
                : $"There is no interest rate in Settings. The home loan keeps the plan it had at {BudgetHomeLoanFormModel.Percentage(loan.Rate)}.",
            canEdit ? $"{BudgetLinks.HomeLoan(year)}/remove" : null);
    }

    private static string Month(DateOnly month) => month.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
}

/// <summary>A month of the home loan, in whole rand.</summary>
/// <param name="Name">The month's name.</param>
/// <param name="Interest">Its interest.</param>
/// <param name="Capital">Its capital.</param>
/// <param name="OwedAtEnd">What is owed at its end.</param>
public sealed record BudgetHomeLoanMonth(string Name, string Interest, string Capital, string OwedAtEnd);

/// <summary>
/// What each line of the home loan is called in the setup form.
/// </summary>
/// <param name="Kind">What the line is for.</param>
/// <param name="Name">The name of its field.</param>
/// <param name="Label">What the form calls it.</param>
/// <param name="IsWorkedOut">Whether the loan works out its amount, so it is always there.</param>
/// <param name="HasAmount">Whether the form asks what a new line plans each month.</param>
public sealed record BudgetHomeLoanLineField(HomeLoanLineKind Kind, string Name, string Label, bool IsWorkedOut = false, bool HasAmount = false)
{
    /// <summary>The value for a new line.</summary>
    public const string NewLine = "new";

    /// <summary>The lines, in the form's order.</summary>
    public static IReadOnlyList<BudgetHomeLoanLineField> All { get; } =
    [
        new(HomeLoanLineKind.Interest, "interest", "Interest", IsWorkedOut: true),
        new(HomeLoanLineKind.Capital, "capital", "Capital", IsWorkedOut: true),
        new(HomeLoanLineKind.ExtraPayments, "extraPayments", "Extra payments"),
        new(HomeLoanLineKind.HomeownersInsurance, "homeownersInsurance", "Homeowner's insurance", HasAmount: true),
        new(HomeLoanLineKind.BondInsurance, "bondInsurance", "Bond insurance", HasAmount: true),
        new(HomeLoanLineKind.MonthlyFee, "monthlyFee", "Bank's monthly fee", HasAmount: true)
    ];

    /// <summary>The name of the field for its amount.</summary>
    public string AmountName => $"{Name}Amount";
}

/// <summary>
/// The setup form as typed.
/// </summary>
/// <param name="Owed">What is owed.</param>
/// <param name="OwedAtEndOf">The month at the end of which it is owed, such as "2026-12".</param>
/// <param name="MonthsLeft">The months left.</param>
/// <param name="Lines">Each line's choice, by field name: "new", a line's ID, or empty for none.</param>
/// <param name="Amounts">What each new line plans, by field name.</param>
/// <param name="Payers">Who pays for the new lines.</param>
/// <param name="CategoryName">The category for the new lines, or null while the form doesn't ask for one.</param>
/// <param name="RentalUnitId">The rental unit.</param>
/// <param name="RentalPercent">Its percentage.</param>
public sealed record BudgetHomeLoanInput(
    string Owed,
    string OwedAtEndOf,
    string MonthsLeft,
    IReadOnlyDictionary<string, string> Lines,
    IReadOnlyDictionary<string, string> Amounts,
    IReadOnlyList<BudgetLinePayerInput> Payers,
    string? CategoryName,
    string RentalUnitId,
    string RentalPercent)
{
    /// <summary>How a month is sent.</summary>
    public const string MonthFormat = "yyyy-MM";

    /// <summary>
    /// The form before anything is typed: the last month that is over, a new line for everything, and the member who is
    /// using it as the payer.
    /// </summary>
    public static BudgetHomeLoanInput Blank(HomeLoanSetupDto setup, Guid? me) => new(
        string.Empty,
        (setup.Months.Count > 1 ? setup.Months[^2] : setup.Months[0]).ToString(MonthFormat, CultureInfo.InvariantCulture),
        string.Empty,
        BudgetHomeLoanLineField.All.ToDictionary(field => field.Name, _ => BudgetHomeLoanLineField.NewLine),
        new Dictionary<string, string>(),
        [new BudgetLinePayerInput(setup.Members.Any(member => member.Id == me) ? me.ToString()! : string.Empty, "100")],
        null,
        setup.RentalUnits is [var only] ? only.Id.ToString() : string.Empty,
        string.Empty);

    /// <summary>What a form sent.</summary>
    public static BudgetHomeLoanInput From(IFormCollection form) => new(
        form["owed"].ToString(),
        form["owedAtEndOf"].ToString(),
        form["monthsLeft"].ToString(),
        BudgetHomeLoanLineField.All.ToDictionary(field => field.Name, field => form[field.Name].ToString()),
        BudgetHomeLoanLineField.All.Where(field => field.HasAmount).ToDictionary(field => field.Name, field => form[field.AmountName].ToString()),
        BudgetAdjustSplit.RowsFrom(form),
        form.ContainsKey("categoryName") ? form["categoryName"].ToString() : null,
        form["rentalUnitId"].ToString(),
        form["rentalPercent"].ToString());

    /// <summary>
    /// Reads what was typed.
    /// </summary>
    /// <returns>The request, or null with what is wrong.</returns>
    public (SetUpHomeLoanRequest? Request, FormErrors Errors) Read()
    {
        FormErrors errors = FormErrors.None;
        if (!MoneyFormat.TryParse(Owed, out decimal owed) || owed <= 0m || !Money.IsStorable(owed))
        {
            errors.Add("owed", "Enter what you owe in rand, such as 1 000 000.00.");
        }

        if (!DateOnly.TryParseExact(OwedAtEndOf, MonthFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly month))
        {
            errors.Add("owedAtEndOf", "Choose a month.");
        }

        if (!int.TryParse(MonthsLeft.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int monthsLeft)
            || monthsLeft is < 1 or > HomeLoan.MaxMonthsLeft)
        {
            errors.Add("monthsLeft", $"Enter the months left, from 1 to {HomeLoan.MaxMonthsLeft.ToString(CultureInfo.InvariantCulture)}.");
        }

        Dictionary<HomeLoanLineKind, HomeLoanLineValue> lines = ReadLines(errors);
        IReadOnlyList<PayerDto> payers = [];
        if (lines.Values.Any(line => line.LineId is null))
        {
            (List<PayerDto> read, string? problem) = BudgetLineInput.PayersOf(Payers);
            payers = read;
            if (problem is not null)
            {
                errors.Add(BudgetAdjustSplit.PayersKey, problem);
            }
        }

        (Guid? unit, decimal percent) = ReadRentalShare(errors);

        return errors.IsValid
            ? (new SetUpHomeLoanRequest(owed, month, monthsLeft, lines, payers, CategoryName, unit, percent), errors)
            : (null, errors);
    }

    private Dictionary<HomeLoanLineKind, HomeLoanLineValue> ReadLines(FormErrors errors)
    {
        Dictionary<HomeLoanLineKind, HomeLoanLineValue> lines = [];
        foreach (BudgetHomeLoanLineField field in BudgetHomeLoanLineField.All)
        {
            string choice = Lines.GetValueOrDefault(field.Name, string.Empty);
            if (Guid.TryParse(choice, out Guid lineId))
            {
                lines[field.Kind] = new HomeLoanLineValue(lineId);
            }
            else if (choice == BudgetHomeLoanLineField.NewLine)
            {
                lines[field.Kind] = new HomeLoanLineValue(Amount: ReadAmount(field, errors));
            }
            else if (choice.Length > 0 || field.IsWorkedOut)
            {
                errors.Add(field.Name, "Choose a line.");
            }
        }

        return lines;
    }

    private decimal? ReadAmount(BudgetHomeLoanLineField field, FormErrors errors)
    {
        string typed = Amounts.GetValueOrDefault(field.Name, string.Empty);
        if (string.IsNullOrWhiteSpace(typed))
        {
            return null;
        }

        if (MoneyFormat.TryParse(typed, out decimal amount) && amount >= 0m && Money.IsStorable(amount))
        {
            return amount;
        }

        errors.Add(field.AmountName, "Enter an amount in rand, such as 300.00.");
        return null;
    }

    // No percentage means no share, whichever unit is chosen
    private (Guid? Unit, decimal Percent) ReadRentalShare(FormErrors errors)
    {
        if (string.IsNullOrWhiteSpace(RentalPercent))
        {
            return (null, 0m);
        }

        if (!GlobalVariablePresentation.TryParsePercentage(RentalPercent, out decimal percent) || percent is < 0m or > 100m)
        {
            errors.Add("rentalPercent", "Enter a percentage from 0 to 100.");
        }

        if (!Guid.TryParse(RentalUnitId, out Guid unit))
        {
            errors.Add("rentalUnitId", "Choose the rental unit that carries the share.");
        }

        return (unit, percent);
    }
}

/// <summary>
/// The form that sets up the home loan.
/// </summary>
/// <param name="Action">Where it posts.</param>
/// <param name="Input">What it holds.</param>
/// <param name="Months">The months at the end of which the loan can be owed.</param>
/// <param name="Rate">The interest rate the loan starts with, or why there is none.</param>
/// <param name="HasRates">Whether the household has entered an interest rate. Without one the form can't be filled in.</param>
/// <param name="Lines">The line fields, with their choices.</param>
/// <param name="Payers">Who pays for the new lines.</param>
/// <param name="RentalUnits">The household's rental units.</param>
/// <param name="Errors">What is wrong with the form.</param>
public sealed record BudgetHomeLoanFormModel(
    string Action,
    BudgetHomeLoanInput Input,
    IReadOnlyList<MnlOption> Months,
    string Rate,
    bool HasRates,
    IReadOnlyList<BudgetHomeLoanLineRow> Lines,
    BudgetAdjustSplit Payers,
    IReadOnlyList<MnlOption> RentalUnits,
    FormErrors Errors)
{
    /// <summary>The key of a missing interest rate among the form's errors.</summary>
    public const string RateKey = "rate";

    /// <summary>The address where the interest rate is entered.</summary>
    public static string SettingsUrl => SettingsSections.GlobalVariables;

    /// <summary>The form, with what was typed and what was wrong with it.</summary>
    public static BudgetHomeLoanFormModel For(int year, HomeLoanSetupDto setup, BudgetHomeLoanInput input, FormErrors errors)
    {
        MnlOption[] lines = [.. setup.Lines.Select(line => new MnlOption(line.Id.ToString(), line.Name))];
        MnlOption newLine = new(BudgetHomeLoanLineField.NewLine, "A new line");

        return new BudgetHomeLoanFormModel(
            BudgetLinks.HomeLoan(year),
            input,
            [
                .. setup.Months.Select(month => new MnlOption(
                    month.ToString(BudgetHomeLoanInput.MonthFormat, CultureInfo.InvariantCulture),
                    month.ToString("MMMM yyyy", CultureInfo.InvariantCulture)))
            ],
            RateText(setup, input),
            setup.Rates.Count > 0,
            [
                .. BudgetHomeLoanLineField.All.Select(field => new BudgetHomeLoanLineRow(
                    field,
                    input.Lines.GetValueOrDefault(field.Name, string.Empty),
                    input.Amounts.GetValueOrDefault(field.Name, string.Empty),
                    [newLine, .. field.IsWorkedOut ? [] : new[] { new MnlOption(string.Empty, "None") }, .. lines]))
            ],
            new BudgetAdjustSplit([.. setup.Members.Select(member => new MnlOption(member.Id.ToString(), member.DisplayName))], input.Payers),
            [.. setup.RentalUnits.Select(unit => new MnlOption(unit.Id.ToString(), unit.Name))],
            errors);
    }

    /// <summary>A percentage as the page shows it, such as "10.50%".</summary>
    public static string Percentage(decimal percent) => $"{MoneyFormat.Number(percent)}%";

    /// <summary>The form's errors for a refusal: a problem with a field shows by it, anything else on the form.</summary>
    public static FormErrors ErrorsFor(BudgetError error) => error switch
    {
        InvalidHomeLoanOwedError => FormErrors.None.Add("owed", error.Message),
        InvalidHomeLoanMonthError => FormErrors.None.Add("owedAtEndOf", error.Message),
        InvalidHomeLoanMonthsLeftError => FormErrors.None.Add("monthsLeft", error.Message),
        HomeLoanRateMissingError missing => FormErrors.None.Add(RateKey, $"There is no interest rate that counts on {GlobalVariablePresentation.Date(missing.On)}. Enter one in Settings first."),
        HomeLoanLineNotUsableError line => FormErrors.None.Add(BudgetHomeLoanLineField.All.Single(field => field.Kind == line.Kind).Name, error.Message),
        InvalidRentalShareError => FormErrors.None.Add("rentalPercent", error.Message),
        RentalUnitNotFoundError => FormErrors.None.Add("rentalUnitId", error.Message),
        InvalidPayersError or PayerNotAMemberError => FormErrors.None.Add(BudgetAdjustSplit.PayersKey, error.Message),
        CategoryNameTakenError => FormErrors.None.Add("categoryName", "The new lines need a category of their own, and the budget has one with this name that holds lines. Give another name."),
        InvalidCategoryNameError => FormErrors.None.Add("categoryName", error.Message),
        _ => FormErrors.None.AddForm(error.Message)
    };

    // The rate that counts on the first day the loan would be planned for
    private static string RateText(HomeLoanSetupDto setup, BudgetHomeLoanInput input)
    {
        DateOnly month = DateOnly.TryParseExact(input.OwedAtEndOf, BudgetHomeLoanInput.MonthFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly chosen)
            ? chosen
            : setup.Months.FirstOrDefault();
        DateOnly first = month.AddMonths(1);

        return setup.Rates.LastOrDefault(rate => rate.CountsFrom <= first) is { } rate
            ? $"{Percentage(rate.Percent)}, since {GlobalVariablePresentation.Date(rate.CountsFrom)}"
            : $"None on {GlobalVariablePresentation.Date(first)}";
    }
}

/// <summary>
/// A line's field in the setup form.
/// </summary>
/// <param name="Field">What the line is.</param>
/// <param name="Choice">The choice: "new", a line's ID, or empty for none.</param>
/// <param name="Amount">What was typed for a new line.</param>
/// <param name="Options">The choices.</param>
public sealed record BudgetHomeLoanLineRow(BudgetHomeLoanLineField Field, string Choice, string Amount, IReadOnlyList<MnlOption> Options)
{
    /// <summary>The id of the select.</summary>
    public string Id => $"home-loan-{Field.Name}";

    /// <summary>The id of the amount.</summary>
    public string AmountId => $"home-loan-{Field.AmountName}";
}
