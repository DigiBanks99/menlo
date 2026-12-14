using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;
using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// A category's form, open under its row in the grid: each of its lines' monthly amount, and the one month they apply
/// from. Saving commits them all from that month.
/// </summary>
/// <param name="Action">Where the form posts its commit.</param>
/// <param name="RefreshUrl">Where it asks for itself again when another month is chosen, to show that month's amounts.</param>
/// <param name="Title">The form's heading: the category's name.</param>
/// <param name="Panel">The open side rail section's key, or empty, so the page keeps it open after saving.</param>
/// <param name="Open">The categories open in the grid, as the address names them, or empty, so the page keeps them open after saving.</param>
/// <param name="FromMonth">The chosen month, as the form sends it, such as "7"; empty when no month can be chosen.</param>
/// <param name="Months">The months it can apply from: the current month to December, or every month of a later year.</param>
/// <param name="Lines">Its lines, by name.</param>
/// <param name="CancelUrl">The address of the page with the form closed.</param>
/// <param name="Message">Why there is nothing to save, or null when there is.</param>
/// <param name="AddLineUrl">The address of the panel that adds a line to the category, or null when its year can no
/// longer change.</param>
/// <param name="AddLineLabel">The add-a-line button's text.</param>
/// <param name="Errors">What is wrong with the form.</param>
public sealed record BudgetPlanFormModel(
    string Action,
    string RefreshUrl,
    string Title,
    string Panel,
    string Open,
    string FromMonth,
    IReadOnlyList<MnlOption> Months,
    IReadOnlyList<BudgetPlanFormLine> Lines,
    string CancelUrl,
    string? Message,
    string? AddLineUrl,
    string AddLineLabel,
    FormErrors Errors,
    string? AddChildUrl = null,
    string? AddChildLabel = null,
    string MenuUrl = "",
    string MenuLabel = "",
    bool HoldsLines = true,
    string Fold = "")
{
    /// <summary>The id of the form's element.</summary>
    public const string Id = "budget-plan-form";

    /// <summary>Whether it can be saved: it holds lines, has some, and a month they can apply from.</summary>
    public bool CanSave => HoldsLines && Message is null;

    /// <summary>The address that commits a category's amounts.</summary>
    public static string ActionUrl(int year, Guid categoryId) =>
        $"{BudgetCategoryEditFormModel.ActionUrl(year, categoryId)}/commits";

    /// <summary>
    /// The form for a category of the plan.
    /// </summary>
    /// <param name="query">The page's state: its year and open section.</param>
    /// <param name="category">The category, with its lines.</param>
    /// <param name="currentMonth">The current month: no earlier month is offered.</param>
    /// <param name="fromMonth">The month chosen, or null for the earliest one offered.</param>
    /// <param name="typed">What was typed for each line, by line ID, shown instead of its planned amount.</param>
    /// <param name="errors">What is wrong with the form.</param>
    public static BudgetPlanFormModel For(
        BudgetQuery query,
        PlanCategoryDto category,
        DateOnly currentMonth,
        int? fromMonth = null,
        IReadOnlyDictionary<Guid, string>? typed = null,
        FormErrors? errors = null,
        bool holdsLines = true,
        PrototypeInline? inline = null)
    {
        int[] open = OpenMonths(query.Year, currentMonth);
        int? from = fromMonth is { } chosen && open.Contains(chosen) ? chosen : open.Length > 0 ? open[0] : null;
        string year = query.Year.ToString(CultureInfo.InvariantCulture);

        string? message = (open.Length, category.Lines.Count) switch
        {
            (0, _) => $"Every month of {year} is frozen: its plan can no longer change.",
            (_, 0) => $"{category.Name} has no lines yet. Add one, then set its amount here.",
            _ => null
        };

        return new BudgetPlanFormModel(
            ActionUrl(query.Year, category.Id),
            $"{ActionUrl(query.Year, category.Id)}/form",
            category.Name,
            query.Panel ?? string.Empty,
            query.Open ?? string.Empty,
            from?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            [.. open.Select(month => new MnlOption(month.ToString(CultureInfo.InvariantCulture), MonthName(query.Year, month)))],
            [
                .. category.Lines.Select(line => new BudgetPlanFormLine(
                    line.Id,
                    line.Name,
                    line.Direction == LineDirection.Income ? "Income" : null,
                    from is { } month ? line.Months[month - 1] : null,
                    typed?.GetValueOrDefault(line.Id),
                    BudgetLinePanelModel.EditUrl(query.Year, line.Id),
                    BudgetAdjustPanelModel.Url(query.Year, line.Id))
                {
                    Proto = PrototypeFormLine.For(line, from, inline, errors)
                })
            ],
            (query with { Edit = null }).Url(),
            message,
            holdsLines && open.Length > 0 ? BudgetLinePanelModel.NewUrl(query.Year, category.Id) : null,
            $"Add a line to {category.Name}",
            errors ?? FormErrors.None,
            category.ParentId is null ? BudgetCategoryFormModel.NewUrl(query.Year, category.Id) : null,
            $"Add a subcategory to {category.Name}",
            BudgetCategoryPanelModel.Url(query.Year, category.Id),
            $"Rename, move or remove {category.Name}",
            holdsLines,
            query.Fold ?? string.Empty);
    }

    /// <summary>The months of a year whose plan can still change: from the current month to December.</summary>
    public static int[] OpenMonths(int year, DateOnly currentMonth) =>
        [.. Enumerable.Range(1, 12).Where(month => BudgetCalendar.StateOf(year, month, currentMonth) != BudgetMonthState.Frozen)];

    /// <summary>A month's name in a year, such as "July 2026".</summary>
    public static string MonthName(int year, int month) =>
        new DateOnly(year, month, 1).ToString("MMMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>
    /// The category whose form opens after one is saved: the next one in the grid that isn't set up and holds lines,
    /// starting again from the top once the end is reached. Null when every other one is set up.
    /// </summary>
    /// <param name="plan">The year's plan, read after the save.</param>
    /// <param name="saved">The category just saved.</param>
    public static Guid? NextToSetUp(PlanDto plan, Guid saved)
    {
        // A category with subcategories holds no lines, so it has no form
        PlanCategoryDto[] holding = [.. plan.Categories.Where(category => plan.Categories.All(other => other.ParentId != category.Id))];
        int at = Array.FindIndex(holding, category => category.Id == saved);

        return holding
            .Skip(at + 1)
            .Concat(holding.Take(Math.Max(at, 0)))
            .FirstOrDefault(category => !category.IsSetUp && category.Id != saved)?.Id;
    }

    /// <summary>The key of a line's amount among the form's errors.</summary>
    public static string AmountKey(Guid lineId) => $"amount-{lineId}";
}

/// <summary>
/// A line in a category's form.
/// </summary>
/// <param name="Id">The line's ID, which the form sends beside its amount.</param>
/// <param name="Name">Its name.</param>
/// <param name="DirectionLabel">"Income" for an income line; null for an expense.</param>
/// <param name="Amount">What it plans for the chosen month, or null when no month can be chosen.</param>
/// <param name="Text">What was typed for it, shown instead of the amount; null when nothing was.</param>
/// <param name="EditUrl">The address of the panel that changes, moves or removes it.</param>
/// <param name="AdjustUrl">The address of the panel that adjusts its plan.</param>
public sealed record BudgetPlanFormLine(Guid Id, string Name, string? DirectionLabel, decimal? Amount, string? Text, string EditUrl, string AdjustUrl)
{
    /// <summary>PROTOTYPE. How the line follows a base, if it does or may.</summary>
    public PrototypeFormLine? Proto { get; init; }

    /// <summary>PROTOTYPE. Whether its amount is typed in the form.</summary>
    public bool Typed => Proto is null || Proto is { Following: false, Editing: false };

    /// <summary>The accessible name of the button that opens its panel.</summary>
    public string EditLabel => $"Change or remove {Name}";

    /// <summary>The accessible name of the button that opens its Adjust panel.</summary>
    public string AdjustLabel => $"Adjust {Name}";

    /// <summary>The id of its amount input.</summary>
    public string InputId => $"plan-amount-{Id}";

    /// <summary>The key of its amount among the form's errors.</summary>
    public string ErrorKey => BudgetPlanFormModel.AmountKey(Id);

    /// <summary>The label of its amount input.</summary>
    public string Label => DirectionLabel is null ? Name : $"{Name} ({DirectionLabel})";
}

/// <summary>PROTOTYPE. What the category form was sent about percentages (variant C): the lines switched to a
/// percentage or back, and what was typed for each.</summary>
public sealed record PrototypeInline(
    IReadOnlySet<Guid> On,
    IReadOnlySet<Guid> Off,
    IReadOnlyDictionary<Guid, (string Rate, string Base)> Typed)
{
    public static PrototypeInline From(IEnumerable<KeyValuePair<string, Microsoft.Extensions.Primitives.StringValues>> values)
    {
        Dictionary<string, Microsoft.Extensions.Primitives.StringValues> all = values.ToDictionary(v => v.Key, v => v.Value);
        Microsoft.Extensions.Primitives.StringValues Get(string key) => all.TryGetValue(key, out var v) ? v : default;
        HashSet<Guid> off = [.. Get("pctOff").Select(v => Guid.TryParse(v, out Guid id) ? id : Guid.Empty)];
        HashSet<Guid> on = [.. Get("pctOn").Select(v => Guid.TryParse(v, out Guid id) ? id : Guid.Empty).Where(id => !off.Contains(id))];
        var ids = Get("pctLineId");
        var rates = Get("pctRate");
        var bases = Get("pctBase");
        Dictionary<Guid, (string, string)> typed = [];
        for (int i = 0; i < ids.Count; i++)
        {
            if (Guid.TryParse(ids[i], out Guid id) && !off.Contains(id))
            {
                typed[id] = (i < rates.Count ? rates[i] ?? "" : "", i < bases.Count ? bases[i] ?? "" : "");
            }
        }

        return new(on, off, typed);
    }
}

/// <summary>PROTOTYPE. A line of the category form that follows a base, or (variant C) may be set to.</summary>
public sealed record PrototypeFormLine(
    Guid Id,
    bool Following,
    bool Editing,
    bool OfferPercent,
    string Amount,
    string Describe,
    string Rate,
    string Base,
    IReadOnlyList<MnlOption> Options,
    string? Error)
{
    public string RateId => $"pct-rate-{Id}";

    public string BaseId => $"pct-base-{Id}";

    public string OnVals => $"{{\"pctOn\":\"{Id}\"}}";

    public string OffVals => $"{{\"pctOff\":\"{Id}\"}}";

    public static string ErrorKey(Guid id) => $"pct-{id}";

    internal static PrototypeFormLine? For(PlanLineDto line, int? from, PrototypeInline? inline, FormErrors? errors)
    {
        if (PrototypePercent.Current is not { } s)
        {
            return null;
        }

        bool c = PrototypePercent.Variant == "C";
        bool isEvent = line.LineType == LineType.Event;
        PrototypeFollow? follow = s.Of(line.Id);
        bool off = inline?.Off.Contains(line.Id) == true;
        bool editing = c && !off && !isEvent && (follow is not null || inline?.On.Contains(line.Id) == true || inline?.Typed.ContainsKey(line.Id) == true);
        bool following = follow is not null && !(c && off);
        (string rate, string key) = inline?.Typed.TryGetValue(line.Id, out var t) == true
            ? t
            : follow is null ? ("", "") : (PrototypePercent.Rate(follow.Rate), follow.Base);
        return new(
            line.Id,
            following,
            editing,
            c && !editing && !isEvent,
            from is { } month && following ? MoneyFormat.Rand(s.Months(line.Id)[month - 1]) : "",
            follow is null ? "" : s.Describe(follow),
            rate,
            key,
            s.Options(line.Id),
            errors?.For(ErrorKey(line.Id)));
    }
}
