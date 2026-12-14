// PROTOTYPE, throwaway: branch prototype/1049-percentage-lines. Never merge.
// Question: where should a person set, see, change and clear "a line is a percentage of another line" on the budget
// page? Three variants, switched by the bar at the bottom of the budget page:
//   A  A new action in the line's Adjust panel
//   B  Fields in the line's edit panel (the "..." button)
//   C  Inline in the category form, beside the amounts
// Every variant shares how a followed line shows: read-only in the category form, its months worked out in the grid
// with a "P" layer letter. Who follows what lives in memory only (the store below) and is lost on restart; the real
// plan is never changed by it. A payslip tax line with a real tax rate shows as following its payslip's gross.
using Menlo.Api.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;
using System.Collections.Concurrent;
using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>PROTOTYPE. A line following a base: another line's ID, or "gross:" and a payslip's ID.</summary>
internal sealed record PrototypeFollow(decimal Rate, string Base);

/// <summary>PROTOTYPE. What the prototype needs from the plan: its lines, its payslips and the current month.</summary>
internal sealed record PrototypeSnapshot(PlanDto Plan, IReadOnlyList<ViewPayslipDto> Payslips, DateOnly CurrentMonth);

/// <summary>PROTOTYPE. The variant on show, the store and the sums.</summary>
internal static class PrototypePercent
{
    public const string GrossPrefix = "gross:";

    public static readonly IReadOnlyDictionary<string, string> Variants = new Dictionary<string, string>
    {
        ["A"] = "Adjust panel action",
        ["B"] = "Line edit panel",
        ["C"] = "Inline in the category form"
    };

    /// <summary>The variant on show. One person tries the prototype at a time.</summary>
    public static string Variant { get; set; } = "A";

    // A line's entry: who it follows, or null when the prototype cleared a real tax rate
    private static readonly ConcurrentDictionary<Guid, PrototypeFollow?> Store = new();

    /// <summary>The latest plan read, so models built without a request can still read it.</summary>
    public static PrototypeSnapshot? Current { get; private set; }

    public static async Task<PrototypeSnapshot?> LoadAsync(HttpContext context, int year, PlanDto? plan = null)
    {
        IServiceProvider services = context.RequestServices;
        CancellationToken cancellationToken = context.RequestAborted;
        plan ??= await services.GetRequiredService<BudgetPlanHandlers>().GetAsync(year, cancellationToken);
        if (plan is null)
        {
            return null;
        }

        CSharpFunctionalExtensions.Result<BudgetViewDto, BudgetError> view = await services.GetRequiredService<BudgetViewHandlers>().GetHouseholdAsync(year, cancellationToken);
        DateOnly currentMonth = BudgetCalendar.CurrentMonth(services.GetRequiredService<TimeProvider>().GetUtcNow());
        Current = new PrototypeSnapshot(plan, view.IsSuccess ? view.Value.Payslips : [], currentMonth);
        return Current;
    }

    public static void Set(Guid lineId, PrototypeFollow follow) => Store[lineId] = follow;

    public static void Clear(Guid lineId) => Store[lineId] = null;

    public static IEnumerable<PlanLineDto> Lines(this PrototypeSnapshot s) => s.Plan.Categories.SelectMany(c => c.Lines);

    public static PlanLineDto? Line(this PrototypeSnapshot s, Guid id) => s.Lines().FirstOrDefault(l => l.Id == id);

    /// <summary>Who a line follows, or null when its amounts are typed.</summary>
    public static PrototypeFollow? Of(this PrototypeSnapshot s, Guid lineId)
    {
        if (Store.TryGetValue(lineId, out PrototypeFollow? stored))
        {
            return stored;
        }

        if (s.Line(lineId)?.TaxRate is { } rate
            && s.Payslips.FirstOrDefault(p => p.Lines.Any(l => l.Line.LineId == lineId)) is { } payslip)
        {
            return new PrototypeFollow(rate, GrossPrefix + payslip.Id);
        }

        return null;
    }

    public static string BaseName(this PrototypeSnapshot s, string key) =>
        key.StartsWith(GrossPrefix, StringComparison.Ordinal)
            ? $"gross pay ({s.Payslips.FirstOrDefault(p => GrossPrefix + p.Id == key)?.Name ?? "a payslip"})"
            : s.Line(Guid.Parse(key))?.Name ?? "a removed line";

    public static string Rate(decimal rate) => rate.ToString("0.####", CultureInfo.InvariantCulture);

    public static string Describe(this PrototypeSnapshot s, PrototypeFollow f) => $"{Rate(f.Rate)}% of {s.BaseName(f.Base)}";

    /// <summary>A line's twelve months: worked out from its base in months that can change, as planned otherwise.</summary>
    public static decimal[] Months(this PrototypeSnapshot s, Guid lineId, int depth = 0)
    {
        decimal[] planned = [.. s.Line(lineId)?.Months ?? new decimal[12]];
        if (depth > 10 || s.Of(lineId) is not { } follow)
        {
            return planned;
        }

        decimal[] baseMonths = s.BaseMonths(follow.Base, depth + 1);
        for (int month = 1; month <= 12; month++)
        {
            if (BudgetCalendar.StateOf(s.Plan.Year, month, s.CurrentMonth) != BudgetMonthState.Frozen)
            {
                planned[month - 1] = decimal.Round(baseMonths[month - 1] * follow.Rate / 100m, 2);
            }
        }

        return planned;
    }

    public static decimal[] BaseMonths(this PrototypeSnapshot s, string key, int depth = 0)
    {
        if (!key.StartsWith(GrossPrefix, StringComparison.Ordinal))
        {
            return s.Months(Guid.Parse(key), depth);
        }

        decimal[] gross = new decimal[12];
        ViewPayslipDto? payslip = s.Payslips.FirstOrDefault(p => GrossPrefix + p.Id == key);
        foreach (ViewPayslipLineDto line in payslip?.Lines.Where(l => l.Kind == nameof(PayslipKind.Earning)) ?? [])
        {
            decimal[] months = s.Months(line.Line.LineId, depth);
            for (int i = 0; i < 12; i++)
            {
                gross[i] += months[i];
            }
        }

        return gross;
    }

    /// <summary>The bases a line can follow: each payslip's gross, then every other line, by category.</summary>
    public static IReadOnlyList<MnlOption> Options(this PrototypeSnapshot s, Guid lineId)
    {
        List<MnlOption> options = [.. s.Payslips.Select(p => new MnlOption(GrossPrefix + p.Id, $"Gross pay: {p.Name}"))
            .Where(o => !DependsOn(s, o.Value, lineId))];
        foreach (PlanCategoryDto category in s.Plan.Categories)
        {
            string path = category.ParentId is { } parent && s.Plan.Categories.FirstOrDefault(c => c.Id == parent) is { } top
                ? $"{top.Name} › {category.Name}"
                : category.Name;
            options.AddRange(category.Lines
                .Where(l => l.Id != lineId && !DependsOn(s, l.Id.ToString(), lineId))
                .Select(l => new MnlOption(l.Id.ToString(), $"{path} › {l.Name}")));
        }

        return options;
    }

    /// <summary>Why a line can't follow a base, or null when it can.</summary>
    public static string? Problem(this PrototypeSnapshot s, Guid lineId, string? rateText, string? key, out PrototypeFollow? follow)
    {
        follow = null;
        PlanLineDto? line = s.Line(lineId);
        if (line?.LineType == LineType.Event)
        {
            return "An event line can't be a percentage of another line: it has amounts only in the months you choose.";
        }

        if (!decimal.TryParse(rateText?.Trim().TrimEnd('%'), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal rate)
            || rate is < 0 or > 100 || decimal.Round(rate, 4) != rate)
        {
            return "Enter a percentage from 0 to 100, with up to four decimals, such as 10 or 32.8002.";
        }

        if (string.IsNullOrEmpty(key))
        {
            return $"Choose what {line?.Name} is a percentage of.";
        }

        if (key == lineId.ToString() || DependsOn(s, key, lineId))
        {
            return $"{line?.Name} can't follow {s.BaseName(key)}: {s.BaseName(key)} is worked out from {line?.Name}.";
        }

        follow = new PrototypeFollow(rate, key);
        return null;
    }

    /// <summary>The lines that follow a line, which stop it being removed.</summary>
    public static IReadOnlyList<string> Followers(this PrototypeSnapshot s, Guid lineId) =>
        [.. s.Lines().Where(l => s.Of(l.Id)?.Base == lineId.ToString()).Select(l => l.Name)];

    // Whether a base is worked out, directly or further down, from the line
    private static bool DependsOn(PrototypeSnapshot s, string key, Guid lineId, int depth = 0)
    {
        if (depth > 10)
        {
            return true;
        }

        if (key.StartsWith(GrossPrefix, StringComparison.Ordinal))
        {
            ViewPayslipDto? payslip = s.Payslips.FirstOrDefault(p => GrossPrefix + p.Id == key);
            return payslip?.Lines.Where(l => l.Kind == nameof(PayslipKind.Earning))
                .Any(l => l.Line.LineId == lineId || DependsOn(s, l.Line.LineId.ToString(), lineId, depth + 1)) == true;
        }

        Guid id = Guid.Parse(key);
        if (id == lineId)
        {
            return true;
        }

        // A payslip's net pay is worked out from every line of the payslip
        if (s.Payslips.FirstOrDefault(p => p.Lines.Any(l => l.IsNetPay && l.Line.LineId == id)) is { } slip
            && slip.Lines.Where(l => !l.IsNetPay).Any(l => l.Line.LineId == lineId || DependsOn(s, l.Line.LineId.ToString(), lineId, depth + 1)))
        {
            return true;
        }

        return s.Of(id) is { } follow && DependsOn(s, follow.Base, lineId, depth + 1);
    }

    /// <summary>The page's grid row for a line, with followed months worked out and a "P" letter.</summary>
    public static BudgetLineRow Overlay(BudgetLineRow row)
    {
        if (Current is not { } s || s.Of(row.Id) is null)
        {
            return row;
        }

        decimal[] months = s.Months(row.Id);
        BudgetLayerLetters letters = new("P", "worked out as a percentage");
        return row with
        {
            Months = [.. months.Select(MoneyFormat.Rand)],
            Total = MoneyFormat.Rand(months.Sum()),
            Amounts = months,
            Layers = [.. Enumerable.Range(0, 12).Select(_ => letters)],
            Note = s.Describe(s.Of(row.Id)!)
        };
    }

    /// <summary>The address that switches the variant and goes back.</summary>
    public static string SwitchUrl(string variant, string back) =>
        $"/budgets/prototype-percent/{variant}?back={Uri.EscapeDataString(back)}";

    public static RouteGroupBuilder MapPrototypePercent(this RouteGroupBuilder budgets)
    {
        budgets.MapGet("prototype-percent/{variant}", (string variant, string? back) =>
        {
            if (Variants.ContainsKey(variant))
            {
                Variant = variant;
            }

            return Results.LocalRedirect(back is { Length: > 0 } && back.StartsWith('/') ? back : "/budgets");
        });
        return budgets;
    }
}

/// <summary>PROTOTYPE. The bar at the bottom of the budget page that switches the variant.</summary>
public sealed record PrototypeSwitcherModel(string Label, string PreviousUrl, string NextUrl)
{
    public static PrototypeSwitcherModel For(string back)
    {
        string[] keys = [.. PrototypePercent.Variants.Keys];
        int at = Array.IndexOf(keys, PrototypePercent.Variant);
        return new(
            $"Prototype {PrototypePercent.Variant}: {PrototypePercent.Variants[PrototypePercent.Variant]}",
            PrototypePercent.SwitchUrl(keys[(at + keys.Length - 1) % keys.Length], back),
            PrototypePercent.SwitchUrl(keys[(at + 1) % keys.Length], back));
    }
}
