using Menlo.Application.Insights;
using Menlo.Lib.Budget;
using System.Globalization;

namespace Menlo.Api.Ui.Insights;

/// <summary>
/// When a year was worked out, and the button that does it again.
/// </summary>
/// <param name="Year">The year.</param>
/// <param name="IsGoing">Whether a run is going.</param>
/// <param name="Text">How it stands, or <see langword="null"/> when there is nothing to say.</param>
public sealed record InsightsRunModel(int Year, bool IsGoing, string? Text)
{
    /// <summary>The id of its element.</summary>
    public const string Id = "insights-run";

    /// <summary>The address that asks how the last run stands.</summary>
    public const string LatestPath = $"{InsightsQuery.Path}/runs/latest";

    /// <summary>The address that works the year out again.</summary>
    public string StartUrl => $"{InsightsQuery.Path}/{Number(Year)}/runs";

    /// <summary>The attributes of the element, which asks again for as long as a run is going.</summary>
    public IReadOnlyDictionary<string, object> Attributes => IsGoing
        ? new Dictionary<string, object>
        {
            ["hx-get"] = $"{LatestPath}?year={Number(Year)}",
            ["hx-trigger"] = "every 5s",
            ["hx-target"] = "this",
            ["hx-swap"] = "outerHTML"
        }
        : new Dictionary<string, object>();

    /// <summary>
    /// The attributes of the button. While a run is going it is off without losing focus, so that who pressed it with
    /// the keyboard stays where they were.
    /// </summary>
    public IReadOnlyDictionary<string, object> ButtonAttributes => IsGoing
        ? new Dictionary<string, object> { ["id"] = $"{Id}-start", ["aria-disabled"] = "true" }
        : new Dictionary<string, object> { ["id"] = $"{Id}-start" };

    /// <summary>The attributes of the form that works the year out again.</summary>
    public IReadOnlyDictionary<string, object> FormAttributes => new Dictionary<string, object>
    {
        ["hx-post"] = StartUrl,
        ["hx-target"] = $"#{Id}",
        ["hx-swap"] = "outerHTML"
    };

    /// <summary>A year while a run is going.</summary>
    /// <param name="year">The year.</param>
    public static InsightsRunModel Going(int year) => new(year, true, "Working it out…");

    /// <summary>How a year stands.</summary>
    /// <param name="year">The year.</param>
    /// <param name="isGoing">Whether a run is going.</param>
    /// <param name="state">What is kept of it.</param>
    /// <param name="now">The present moment.</param>
    public static InsightsRunModel Of(int year, bool isGoing, KeptState state, DateTimeOffset now)
    {
        if (isGoing)
        {
            return Going(year);
        }

        const string Failed = "The last try didn't finish.";
        string? workedOut = state.WorkedOutAt is { } at ? $"Worked out {When(at, now)}" : null;

        return new InsightsRunModel(year, false, state.LastTryFailed ? workedOut is null ? Failed : $"{workedOut}. {Failed}" : workedOut);
    }

    private static string When(DateTimeOffset at, DateTimeOffset now)
    {
        DateTimeOffset local = TimeZoneInfo.ConvertTime(at, BudgetCalendar.Zone);
        DateOnly today = BudgetCalendar.Today(now);
        return BudgetCalendar.Today(at) == today
            ? $"today at {local.ToString("HH:mm", CultureInfo.InvariantCulture)}"
            : $"on {local.ToString(local.Year == today.Year ? "d MMMM" : "d MMMM yyyy", CultureInfo.InvariantCulture)}";
    }

    private static string Number(int year) => year.ToString(CultureInfo.InvariantCulture);
}
