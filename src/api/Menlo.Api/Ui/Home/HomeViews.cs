using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget;
using Menlo.Ui.Components;
using System.Globalization;

namespace Menlo.Api.Ui.Home;

/// <summary>
/// The state in Home's address.
/// </summary>
/// <param name="Member">The member whose month Home shows, or <see langword="null"/> for the household's.</param>
/// <param name="Task">The position of the open task, from 1. A position that has no task opens the nearest one.</param>
/// <param name="All">Whether every task is listed.</param>
public sealed record HomeQuery(Guid? Member = null, int Task = 1, bool All = false)
{
    /// <summary>
    /// Reads the address. Anything that can't be a member's ID is the household, and anything that isn't a position is
    /// the first task.
    /// </summary>
    public static HomeQuery From(HttpRequest request) => new(
        Guid.TryParse(request.Query["view"], out Guid member) ? member : null,
        int.TryParse(request.Query["task"], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int task) ? task : 1,
        bool.TryParse(request.Query["all"], out bool all) && all);

    /// <summary>The page's address.</summary>
    public string Url()
    {
        List<string> state = [];
        if (Member is { } member)
        {
            state.Add($"view={member}");
        }

        if (Task != 1)
        {
            state.Add($"task={Task.ToString(CultureInfo.InvariantCulture)}");
        }

        if (All)
        {
            state.Add("all=true");
        }

        return state.Count == 0 ? "/" : $"/?{string.Join('&', state)}";
    }
}

/// <summary>
/// Home's region, and how links that change what it shows swap it.
/// </summary>
internal static class HomeRegion
{
    /// <summary>The id of the region's element.</summary>
    public const string Id = "home-region";

    private const string Selector = $"#{Id}";

    // What the id of each link in the view picker starts with
    private const string ViewLink = "home-view-";

    /// <summary>The attributes of a link that chooses a view.</summary>
    public static IReadOnlyDictionary<string, object> Choose(HomeView view)
    {
        Dictionary<string, object> attributes = GoTo(view.Url);
        attributes["id"] = ViewLink + (view.Member?.ToString() ?? "household");
        attributes["data-testid"] = "home-view";
        return attributes;
    }

    /// <summary>
    /// Whether a request comes from the view picker. The swap closes the picker's menu with the link that had focus in
    /// it, so its button takes focus then.
    /// </summary>
    public static bool IsChoice(HttpRequest request) =>
        request.Headers["HX-Trigger"].ToString().StartsWith(ViewLink, StringComparison.Ordinal);

    /// <summary>
    /// What reloads the region after a task was done: it loads the address of its own state when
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

    /// <summary>
    /// Whether a request comes from the region itself: a task was done. The button that had focus is gone with its task,
    /// so the tasks' title takes focus then.
    /// </summary>
    public static bool IsReload(HttpRequest request) => request.Headers["HX-Trigger"] == Id;

    /// <summary>The attributes of a link within Home: it loads an address and swaps the region.</summary>
    public static Dictionary<string, object> GoTo(string url) => new()
    {
        ["hx-get"] = url,
        ["hx-target"] = Selector,
        ["hx-select"] = Selector,
        ["hx-swap"] = "outerHTML",
        ["hx-replace-url"] = "true",
        ["hx-sync"] = $"{Selector}:replace"
    };
}

/// <summary>
/// One choice in Home's view picker: the household or a member, and how their month is going.
/// </summary>
/// <param name="Member">The member, or <see langword="null"/> for the household.</param>
/// <param name="Name">What it is called.</param>
/// <param name="Judgement">The judgement in words.</param>
/// <param name="Tone">The judgement's colour.</param>
/// <param name="Url">The address of Home showing it.</param>
public sealed record HomeView(Guid? Member, string Name, string Judgement, MnlTone Tone, string Url);

/// <summary>
/// Home's view picker.
/// </summary>
/// <param name="Views">The household, then the members by name.</param>
/// <param name="Current">The view Home shows.</param>
/// <param name="TakesFocus">Whether its button takes focus.</param>
public sealed record HomeViewPicker(IReadOnlyList<HomeView> Views, HomeView Current, bool TakesFocus)
{
    /// <summary>The picker for a month.</summary>
    /// <param name="nets">What the month is heading for.</param>
    /// <param name="shown">The member shown, or <see langword="null"/> for the household.</param>
    /// <param name="query">The page's state: each choice keeps it, and changes the view.</param>
    /// <param name="takesFocus">Whether its button takes focus.</param>
    public static HomeViewPicker Of(ExpectedNets nets, MemberExpectedNet? shown, HomeQuery query, bool takesFocus)
    {
        List<HomeView> views =
        [
            ViewOf(null, "Household", nets.Household),
            .. nets.Members.Select(member => ViewOf(member.MemberId, member.Name, member.Net))
        ];

        return new HomeViewPicker(views, views.Single(view => view.Member == shown?.MemberId), takesFocus);

        HomeView ViewOf(Guid? member, string name, ExpectedNet net)
        {
            PlanJudgement judgement = PlanJudgement.Of(net.Band);
            return new HomeView(member, name, judgement.Text, judgement.Tone, (query with { Member = member }).Url());
        }
    }
}
