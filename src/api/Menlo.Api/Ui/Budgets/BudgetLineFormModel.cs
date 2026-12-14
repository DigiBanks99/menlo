using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Ui.Components;
using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The panel a category's form opens to add a line, or to change or remove one of its lines.
/// </summary>
/// <param name="Title">The panel's heading.</param>
/// <param name="Subtitle">What the panel is for.</param>
/// <param name="Form">The form that adds or changes the line.</param>
/// <param name="Remove">The form that removes the line; null when adding one.</param>
public sealed record BudgetLinePanelModel(
    string Title,
    string Subtitle,
    BudgetLineFormModel Form,
    BudgetLineRemoveFormModel? Remove = null)
{
    /// <summary>The address of the panel that adds a line to a category.</summary>
    public static string NewUrl(int year, Guid categoryId) =>
        $"{BudgetCategoryEditFormModel.ActionUrl(year, categoryId)}/lines/new";

    /// <summary>The address of the panel that changes or removes a line.</summary>
    public static string EditUrl(int year, Guid lineId) => $"{BudgetLineFormModel.LineUrl(year, lineId)}/edit";

    /// <summary>The panel that adds a line to a category.</summary>
    public static BudgetLinePanelModel ForNew(BudgetLineFormModel form, string categoryName) =>
        new($"Add a line to {categoryName}", "Name it, say who pays for it and who it is for. Its amounts are set in the category's form.", form);

    /// <summary>The panel that changes or removes a line.</summary>
    public static BudgetLinePanelModel ForEdit(int year, LineDto line, BudgetLineFormModel form) =>
        new(line.Name, "Change it, move it to another category, or remove it.", form, BudgetLineRemoveFormModel.For(year, line.Id, line.Name));
}

/// <summary>
/// The choices a line's form offers: the categories it can sit in, the members who can pay for it or be its
/// beneficiary, and the beneficiary tags.
/// </summary>
/// <param name="Categories">The lowest-level categories, labelled with their parent, such as "Home › Water".</param>
/// <param name="Members">The members who have signed in.</param>
/// <param name="Tags">The beneficiary tags.</param>
/// <param name="Payslips">The payslips a line can be put in, each labelled with its owner, such as "Main job (Sam)".</param>
/// <param name="RentalUnits">The household's rental units, which an income line can be utility recovery for.</param>
public sealed record BudgetLineChoices(
    IReadOnlyList<MnlOption> Categories,
    IReadOnlyList<MemberDto> Members,
    IReadOnlyList<BeneficiaryTagDto> Tags,
    IReadOnlyList<MnlOption>? Payslips = null,
    IReadOnlyList<MnlOption>? RentalUnits = null)
{
    /// <summary>The choices for a budget.</summary>
    /// <param name="categories">The budget's top-level categories, each with its subcategories.</param>
    /// <param name="members">The members who have signed in.</param>
    /// <param name="tags">The beneficiary tags.</param>
    /// <param name="payslips">The budget's payslips, with their owners.</param>
    /// <param name="rentalUnits">The household's rental units.</param>
    public static BudgetLineChoices From(
        IReadOnlyList<CategoryDto> categories,
        IReadOnlyList<MemberDto> members,
        IReadOnlyList<BeneficiaryTagDto> tags,
        IReadOnlyList<ViewPayslipDto>? payslips = null,
        IReadOnlyList<RentalUnitDto>? rentalUnits = null) =>
        new(
            [
                .. categories.SelectMany(top => top.Children.Count == 0
                    ? [new MnlOption(top.Id.ToString(), top.Name)]
                    : top.Children.Select(child => new MnlOption(child.Id.ToString(), $"{top.Name} › {child.Name}")))
            ],
            members,
            tags,
            [
                .. (payslips ?? []).Select(payslip => new MnlOption(
                    payslip.Id.ToString(),
                    members.FirstOrDefault(member => member.Id == payslip.OwnerId) is { } owner
                        ? $"{payslip.Name} ({owner.DisplayName})"
                        : payslip.Name))
            ],
            [.. (rentalUnits ?? []).Select(unit => new MnlOption(unit.Id.ToString(), unit.Name))]);

    /// <summary>Whether a category is one a line can sit in.</summary>
    public bool HoldsLines(Guid categoryId) => Categories.Any(option => option.Value == categoryId.ToString());
}

/// <summary>
/// What a line's form holds, as typed: every value is the text the form sent, so it can be shown again unchanged.
/// </summary>
/// <param name="CategoryId">The category's ID.</param>
/// <param name="Name">The line's name.</param>
/// <param name="Direction">"expense" or "income"; only a new line chooses it.</param>
/// <param name="LineType">"fixed", "variable", "provision" or "event".</param>
/// <param name="Payers">Each payer row: the member's ID and their share.</param>
/// <param name="Beneficiary">Who it is for: "household", "member:{id}", "tag:{id}" or "new".</param>
/// <param name="NewTag">The name of a new beneficiary tag, used when <paramref name="Beneficiary"/> is "new".</param>
/// <param name="CanBeCut">Whether the agent may suggest cutting it.</param>
/// <param name="PayslipId">The payslip it is in, or empty when it is in none.</param>
/// <param name="PayslipKind">What it is on the payslip, such as "Earning"; empty when it is in none.</param>
/// <param name="RentalUnitId">The rental unit an income line is utility recovery for; empty when it is for none.</param>
public sealed record BudgetLineInput(
    string CategoryId,
    string Name,
    string Direction,
    string LineType,
    IReadOnlyList<BudgetLinePayerInput> Payers,
    string Beneficiary,
    string NewTag,
    bool CanBeCut,
    string PayslipId = "",
    string PayslipKind = "",
    string RentalUnitId = "")
{
    /// <summary>The value of the beneficiary choice for the household.</summary>
    public const string Household = "household";

    /// <summary>The value of the beneficiary choice that adds a new tag.</summary>
    public const string NewTagChoice = "new";

    /// <summary>The key of the payers among the form's errors.</summary>
    public const string PayersKey = "payers";

    /// <summary>A new line's form: an expense the member signed in pays all of, for the household.</summary>
    /// <param name="categoryId">The category it is added to.</param>
    /// <param name="payer">The member signed in, when they are one; null otherwise.</param>
    public static BudgetLineInput Blank(Guid categoryId, Guid? payer) => new(
        categoryId.ToString(),
        string.Empty,
        "expense",
        "fixed",
        [new BudgetLinePayerInput(payer?.ToString() ?? string.Empty, "100")],
        Household,
        string.Empty,
        false);

    /// <summary>A line's form with what it holds now.</summary>
    public static BudgetLineInput Of(LineDto line) => new(
        line.CategoryId.ToString(),
        line.Name,
        line.Direction == LineDirection.Income ? "income" : "expense",
        line.LineType.ToString().ToLowerInvariant(),
        [.. line.Payers.Select(p => new BudgetLinePayerInput(p.UserId.ToString(), p.Percent.ToString(CultureInfo.InvariantCulture)))],
        line.Beneficiary switch
        {
            { MemberId: { } member } => $"member:{member}",
            { TagId: { } tag } => $"tag:{tag}",
            _ => Household
        },
        string.Empty,
        line.CanBeCut,
        line.PayslipId?.ToString() ?? string.Empty,
        line.PayslipKind?.ToString() ?? string.Empty,
        line.RentalUnitId?.ToString() ?? string.Empty);

    /// <summary>What a line's form sent. Payer rows with neither a member nor a share are left out.</summary>
    public static BudgetLineInput From(IFormCollection form)
    {
        List<BudgetLinePayerInput> payers = [];
        for (int i = 0; i < form["payerId"].Count; i++)
        {
            string member = form["payerId"][i] ?? string.Empty;
            string percent = i < form["payerPercent"].Count ? form["payerPercent"][i] ?? string.Empty : string.Empty;
            if (member.Length > 0 || percent.Trim().Length > 0)
            {
                payers.Add(new BudgetLinePayerInput(member, percent.Trim()));
            }
        }

        return new BudgetLineInput(
            form["categoryId"].ToString(),
            form["name"].ToString(),
            form["direction"].ToString(),
            form["lineType"].ToString(),
            payers,
            form["beneficiary"].ToString(),
            form["newTag"].ToString().Trim(),
            form["canBeCut"].ToString() == "true",
            form["payslipId"].ToString(),
            form["payslipKind"].ToString(),
            form["rentalUnitId"].ToString());
    }

    /// <summary>
    /// The line the form describes, or what is wrong with it. The name, and whether the payers are members, are left
    /// to the handler, which says so in the same words as the JSON endpoint.
    /// </summary>
    /// <param name="adding">Whether it is a new line, which also chooses its direction.</param>
    public (BudgetLineValues? Values, FormErrors Errors) Validate(bool adding)
    {
        FormErrors errors = FormErrors.None;

        // The handler checks the name too; checking it first means a new tag isn't made for a line that can't be added
        if (string.IsNullOrWhiteSpace(Name))
        {
            errors = errors.Add("name", "Give the line a name.");
        }

        if (!Guid.TryParse(CategoryId, out Guid categoryId))
        {
            errors = errors.Add("categoryId", "Choose the category the line sits in.");
        }

        LineDirection? direction = Direction switch
        {
            "expense" => LineDirection.Expense,
            "income" => LineDirection.Income,
            _ => null
        };
        if (adding && direction is null)
        {
            errors = errors.Add("direction", "Choose whether the line is an expense or income.");
        }

        LineType? lineType = LineType switch
        {
            "fixed" => Lib.Budget.Entities.LineType.Fixed,
            "variable" => Lib.Budget.Entities.LineType.Variable,
            "provision" => Lib.Budget.Entities.LineType.Provision,
            "event" => Lib.Budget.Entities.LineType.Event,
            _ => null
        };
        if (lineType is null)
        {
            errors = errors.Add("lineType", "Choose the line's type.");
        }

        (List<PayerDto> payers, string? payersProblem) = PayersOf(Payers);
        if (payersProblem is not null)
        {
            errors = errors.Add(PayersKey, payersProblem);
        }

        BeneficiaryDto? beneficiary = null;
        bool newTag = Beneficiary == NewTagChoice;
        if (newTag)
        {
            if (NewTag.Length == 0)
            {
                errors = errors.Add("newTag", "Type the name of the new tag, such as Child A.");
            }
        }
        else
        {
            beneficiary = BeneficiaryOf(Beneficiary);
            if (beneficiary is null)
            {
                errors = errors.Add("beneficiary", "Choose who the line is for.");
            }
        }

        // A payslip line has a kind; a line in no payslip has none
        Guid? payslipId = null;
        PayslipKind? payslipKind = null;
        if (PayslipId.Length > 0)
        {
            if (!Guid.TryParse(PayslipId, out Guid payslip))
            {
                errors = errors.Add("payslipId", "Choose a payslip from the list.");
            }
            else
            {
                payslipId = payslip;
            }

            if (Enum.TryParse(PayslipKind, out PayslipKind kind) && Enum.IsDefined(kind))
            {
                payslipKind = kind;
            }
            else
            {
                errors = errors.Add("payslipKind", "Choose what the line is on the payslip.");
            }
        }

        // Utility recovery is chosen when the line is added, and only an income line can be it
        Guid? rentalUnitId = null;
        if (adding && RentalUnitId.Length > 0)
        {
            if (!Guid.TryParse(RentalUnitId, out Guid unit))
            {
                errors = errors.Add("rentalUnitId", "Choose a rental unit from the list.");
            }
            else if (direction != LineDirection.Income)
            {
                errors = errors.Add("rentalUnitId", "Only an income line can be utility recovery for a rental unit.");
            }
            else
            {
                rentalUnitId = unit;
            }
        }

        return errors.IsValid
            ? (new BudgetLineValues(categoryId, Name, direction, lineType!.Value, payers, beneficiary, newTag ? NewTag : null, CanBeCut, payslipId, payslipKind, rentalUnitId), errors)
            : (null, errors);
    }

    // Whole percentages from 1 to 100, each member once, adding to 100
    internal static (List<PayerDto> Payers, string? Problem) PayersOf(IReadOnlyList<BudgetLinePayerInput> rows)
    {
        List<PayerDto> payers = [];
        if (rows.Count == 0)
        {
            return (payers, "Add who pays for the line.");
        }

        foreach (BudgetLinePayerInput row in rows)
        {
            if (!Guid.TryParse(row.MemberId, out Guid member))
            {
                return (payers, "Choose who pays on every row.");
            }

            if (!int.TryParse(row.Percent, NumberStyles.None, CultureInfo.InvariantCulture, out int percent) || percent is < 1 or > 100)
            {
                return (payers, "Each share is a whole percentage from 1 to 100.");
            }

            if (payers.Any(p => p.UserId == member))
            {
                return (payers, "Each member pays on one row only.");
            }

            payers.Add(new PayerDto(member, percent));
        }

        int total = payers.Sum(p => p.Percent);
        return total == 100
            ? (payers, null)
            : (payers, $"The shares add to {total.ToString(CultureInfo.InvariantCulture)}%. They must add to 100%.");
    }

    private static BeneficiaryDto? BeneficiaryOf(string value)
    {
        if (value == Household)
        {
            return new BeneficiaryDto(Household: true);
        }

        string[] parts = value.Split(':', 2);
        if (parts.Length != 2 || !Guid.TryParse(parts[1], out Guid id))
        {
            return null;
        }

        return parts[0] switch
        {
            "member" => new BeneficiaryDto(MemberId: id),
            "tag" => new BeneficiaryDto(TagId: id),
            _ => null
        };
    }

    /// <summary>
    /// The form's errors for a handler's refusal: a problem with a field shows by it, anything else on the form.
    /// </summary>
    public static FormErrors ErrorsFor(BudgetError error) => error switch
    {
        InvalidLineNameError => FormErrors.None.Add("name", error.Message),
        InvalidLineDirectionError => FormErrors.None.Add("direction", error.Message),
        InvalidLineTypeError => FormErrors.None.Add("lineType", error.Message),
        PayslipNotFoundError => FormErrors.None.Add("payslipId", error.Message),
        InvalidPayslipKindError or InvalidPayslipLineError => FormErrors.None.Add("payslipKind", error.Message),
        InvalidPayersError or PayerNotAMemberError => FormErrors.None.Add(PayersKey, error.Message),
        UtilityRecoveryNotIncomeError or RentalUnitNotFoundError => FormErrors.None.Add("rentalUnitId", error.Message),
        InvalidBeneficiaryError or BeneficiaryNotAMemberError or BeneficiaryTagNotFoundError =>
            FormErrors.None.Add("beneficiary", error.Message),
        InvalidBeneficiaryTagNameError or BeneficiaryTagNameTakenError => FormErrors.None.Add("newTag", error.Message),
        CategoryNotLowestLevelError or CategoryNotFoundError => FormErrors.None.Add("categoryId", error.Message),
        _ => FormErrors.None.AddForm(error.Message)
    };
}

/// <summary>A payer row as typed: the member's ID and their share, such as "50".</summary>
public sealed record BudgetLinePayerInput(string MemberId, string Percent);

/// <summary>
/// A line's values, read from its form.
/// </summary>
/// <param name="CategoryId">The category it sits in.</param>
/// <param name="Name">Its name.</param>
/// <param name="Direction">Whether it is income or an expense; null when changing a line, which keeps its own.</param>
/// <param name="LineType">Its type.</param>
/// <param name="Payers">Who pays for it.</param>
/// <param name="Beneficiary">Who it is for; null when it is for a new tag.</param>
/// <param name="NewTag">The name of the new beneficiary tag it is for, or null.</param>
/// <param name="CanBeCut">Whether the agent may suggest cutting it.</param>
/// <param name="PayslipId">The payslip it is in, or null.</param>
/// <param name="PayslipKind">What it is on the payslip; null when it is in none.</param>
/// <param name="RentalUnitId">The rental unit an income line is utility recovery for, or null.</param>
public sealed record BudgetLineValues(
    Guid CategoryId,
    string Name,
    LineDirection? Direction,
    LineType LineType,
    IReadOnlyList<PayerDto> Payers,
    BeneficiaryDto? Beneficiary,
    string? NewTag,
    bool CanBeCut,
    Guid? PayslipId = null,
    PayslipKind? PayslipKind = null,
    Guid? RentalUnitId = null);

/// <summary>
/// The form that adds a line or changes one, with what was typed and what was wrong with it.
/// </summary>
/// <param name="Action">Where it sends the line.</param>
/// <param name="IsNew">Whether it adds a line (it posts) or changes one (it puts).</param>
/// <param name="Input">What it holds.</param>
/// <param name="Categories">The categories the line can move to; empty when adding, which keeps the category.</param>
/// <param name="DirectionText">"Expense" or "Income", shown when changing a line, whose direction can't change.</param>
/// <param name="Members">The members who can pay for it.</param>
/// <param name="Beneficiaries">Who it can be for: the household, each member, each tag and a new tag.</param>
/// <param name="Errors">What is wrong with it.</param>
/// <param name="Payslips">The payslips it can be put in, empty when the budget has none.</param>
/// <param name="InPayslip">Whether it is in a payslip now, which it can't leave: it can move to another one.</param>
/// <param name="RentalUnits">The rental units an income line can be utility recovery for.</param>
public sealed record BudgetLineFormModel(
    string Action,
    bool IsNew,
    BudgetLineInput Input,
    IReadOnlyList<MnlOption> Categories,
    string DirectionText,
    IReadOnlyList<MnlOption> Members,
    IReadOnlyList<MnlOption> Beneficiaries,
    FormErrors Errors,
    IReadOnlyList<MnlOption> Payslips,
    bool InPayslip = false,
    IReadOnlyList<MnlOption>? RentalUnits = null)
{
    /// <summary>PROTOTYPE (variant B). Whether the line's amount is typed or a percentage of another line.</summary>
    public PrototypeLineFields? Percent { get; init; }

    /// <summary>The choices of direction.</summary>
    public static IReadOnlyList<MnlOption> Directions { get; } = [new("expense", "Expense"), new("income", "Income")];

    /// <summary>The choices of line type.</summary>
    public static IReadOnlyList<MnlOption> LineTypes { get; } =
    [
        new("fixed", "Fixed: the same each month"),
        new("variable", "Variable: changes from month to month"),
        new("provision", "Provision: an amount for the year"),
        new("event", "Event: only in some months")
    ];

    /// <summary>The address that adds a line to a year's budget.</summary>
    public static string AddUrl(int year) => $"{BudgetQuery.Path}/{year.ToString(CultureInfo.InvariantCulture)}/lines";

    /// <summary>The address of a line, which the form changes and the remove button removes.</summary>
    public static string LineUrl(int year, Guid lineId) => $"{AddUrl(year)}/{lineId}";

    /// <summary>The form that adds a line.</summary>
    public static BudgetLineFormModel ForNew(int year, BudgetLineInput input, BudgetLineChoices choices, FormErrors errors) =>
        Create(AddUrl(year), true, input, [], string.Empty, choices, errors);

    /// <summary>The form that changes a line.</summary>
    public static BudgetLineFormModel ForEdit(int year, LineDto line, BudgetLineInput input, BudgetLineChoices choices, FormErrors errors) =>
        Create(
            LineUrl(year, line.Id),
            false,
            input,
            choices.Categories,
            line.Direction == LineDirection.Income ? "Income" : "Expense",
            choices,
            errors,
            line.PayslipId is not null);

    private static BudgetLineFormModel Create(
        string action,
        bool isNew,
        BudgetLineInput input,
        IReadOnlyList<MnlOption> categories,
        string directionText,
        BudgetLineChoices choices,
        FormErrors errors,
        bool inPayslip = false) =>
        new(
            action,
            isNew,
            input,
            categories,
            directionText,
            [.. choices.Members.Select(m => new MnlOption(m.Id.ToString(), m.DisplayName))],
            [
                new MnlOption(BudgetLineInput.Household, "The household"),
                .. choices.Members.Select(m => new MnlOption($"member:{m.Id}", m.DisplayName)),
                .. choices.Tags.Select(t => new MnlOption($"tag:{t.Id}", t.Name)),
                new MnlOption(BudgetLineInput.NewTagChoice, "Someone else: a new tag")
            ],
            errors,
            choices.Payslips ?? [],
            inPayslip,
            choices.RentalUnits ?? []);

    /// <summary>Whether a new line offers the choice of a rental unit it is utility recovery for.</summary>
    public bool OffersRentalUnits => IsNew && RentalUnits is { Count: > 0 };

    /// <summary>The rental unit a line is utility recovery for, which can't change once the line is added; null when it is for none.</summary>
    public string? RecoveryFor => IsNew || Input.RentalUnitId.Length == 0
        ? null
        : RentalUnits?.FirstOrDefault(unit => unit.Value == Input.RentalUnitId)?.Label;

    /// <summary>The submit button's text.</summary>
    public string SubmitLabel => IsNew ? "Add line" : "Save";

    /// <summary>The payer rows to show: at least one.</summary>
    public IReadOnlyList<BudgetLinePayerInput> PayerRows =>
        Input.Payers.Count > 0 ? Input.Payers : [new BudgetLinePayerInput(string.Empty, "100")];

    /// <summary>The shares' total as shown, such as "100%".</summary>
    public string PayersTotal => $"{PayerRows.Sum(Share).ToString(CultureInfo.InvariantCulture)}%";

    /// <summary>Whether the shares add to 100, as data-on-target.</summary>
    public string PayersOnTarget => PayerRows.Sum(Share) == 100 ? "true" : "false";

    private static int Share(BudgetLinePayerInput row) =>
        int.TryParse(row.Percent, NumberStyles.None, CultureInfo.InvariantCulture, out int percent) ? percent : 0;
}

/// <summary>
/// The form that removes a line, and why it couldn't when it was refused.
/// </summary>
/// <param name="Action">Where the form sends the removal.</param>
/// <param name="Message">What removing it means.</param>
/// <param name="Label">The button's text.</param>
/// <param name="Error">Why it couldn't be removed, or null.</param>
public sealed record BudgetLineRemoveFormModel(string Action, string Message, string Label, string? Error = null)
{
    /// <summary>The form for a line.</summary>
    public static BudgetLineRemoveFormModel For(int year, Guid lineId, string name) =>
        new(
            BudgetLineFormModel.LineUrl(year, lineId),
            $"Removing {name} can't be undone. A line with payments, or with an amount planned in a month that has passed, can't be removed: end it by saving R0 from this month instead.",
            $"Remove {name}");
}

/// <summary>PROTOTYPE (variant B). The percentage fields of a line's edit panel.</summary>
public sealed record PrototypeLineFields(string Mode, string Rate, string Base, IReadOnlyList<MnlOption> Options)
{
    public static IReadOnlyList<MnlOption> Modes { get; } =
    [
        new("", "Typed in the category's form"),
        new("pct", "A percentage of another line")
    ];

    internal static PrototypeLineFields? For(Guid lineId, IFormCollection? form = null)
    {
        if (PrototypePercent.Variant != "B" || PrototypePercent.Current is not { } s)
        {
            return null;
        }

        PrototypeFollow? follow = s.Of(lineId);
        return form is not null
            ? new(form["pctMode"].ToString(), form["pctRate"].ToString(), form["pctBase"].ToString(), s.Options(lineId))
            : new(follow is null ? "" : "pct", follow is null ? "" : PrototypePercent.Rate(follow.Rate), follow?.Base ?? "", s.Options(lineId));
    }
}
