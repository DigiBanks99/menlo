using Menlo.Api.Ui.Shared;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The htmx attributes of links that change the budget page's state but not its year, such as opening a side rail
/// section. They keep their real address and swap only the budget frame.
/// </summary>
internal static class BudgetRegion
{
    /// <summary>The id of the region the links swap: the side rail and the grid.</summary>
    public const string Id = "budget-frame";

    /// <summary>The selector of the region.</summary>
    public const string Selector = "#" + Id;

    /// <summary>
    /// What reloads the frame when categories change: it loads the address of its own state when
    /// <see cref="UiEvents.BudgetChanged"/> is raised, and swaps itself for the one in the answer.
    /// </summary>
    public static IReadOnlyDictionary<string, object> Reload(string url) => new Dictionary<string, object>
    {
        ["hx-get"] = url,
        ["hx-trigger"] = $"{UiEvents.BudgetChanged} from:body",
        ["hx-target"] = Selector,
        ["hx-select"] = Selector,
        ["hx-swap"] = "outerHTML",
        ["hx-sync"] = $"{Selector}:replace"
    };

    /// <summary>Loads an address and swaps the budget frame for the one in the answer.</summary>
    public static IReadOnlyDictionary<string, object> GoTo(string url) => new Dictionary<string, object>
    {
        ["hx-get"] = url,
        ["hx-target"] = Selector,
        ["hx-select"] = Selector,
        ["hx-swap"] = "outerHTML",
        ["hx-replace-url"] = "true",
        ["hx-sync"] = $"{Selector}:replace"
    };
}
