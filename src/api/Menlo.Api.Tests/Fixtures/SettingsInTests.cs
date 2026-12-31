using Menlo.Api.Tests.Ui;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using System.Text.RegularExpressions;

namespace Menlo.Api.Tests.Fixtures;

/// <summary>
/// The global variables page in Settings as a member uses it: a percentage added, corrected and removed.
/// </summary>
internal static class SettingsInTests
{
    private const string PageUrl = "/settings/global-variables";

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    /// <summary>Adds a percentage, such as for <c>interest-rate</c>.</summary>
    public static Task<HttpResponseMessage> AddFigureAsync(this HttpClient client, string kind, string percent, string countsFrom) =>
        client.HtmxAsync(
            HttpMethod.Post,
            $"{PageUrl}/{kind}/values",
            new Dictionary<string, string> { ["percent"] = percent, ["countsFrom"] = countsFrom });

    /// <summary>Corrects a percentage, as it was at a version or as it is now.</summary>
    public static async Task<HttpResponseMessage> CorrectFigureAsync(this HttpClient client, Guid id, string percent, string countsFrom, string? version = null) =>
        await client.HtmxAsync(HttpMethod.Post, $"{PageUrl}/values/{id}", new Dictionary<string, string>
        {
            ["version"] = version ?? await client.FigureVersionAsync(id),
            ["percent"] = percent,
            ["countsFrom"] = countsFrom
        });

    /// <summary>Removes a value.</summary>
    public static async Task<HttpResponseMessage> RemoveFigureAsync(this HttpClient client, Guid id) =>
        await client.HtmxAsync(
            HttpMethod.Post,
            $"{PageUrl}/values/{id}/remove",
            new Dictionary<string, string> { ["version"] = await client.FigureVersionAsync(id) });

    /// <summary>The version a value's form has.</summary>
    public static async Task<string> FigureVersionAsync(this HttpClient client, Guid id) =>
        (await (await client.HtmxAsync(HttpMethod.Get, $"{PageUrl}/values/{id}/edit")).DocumentAsync()).QuerySelector("input[name='version']")!.GetAttribute("value")!;

    /// <summary>
    /// The toast, with plain spaces: its header is JSON, which writes the space that doesn't break a line as an escape.
    /// </summary>
    public static string Toast(this HttpResponseMessage response) => Regex.Unescape(response.Triggers()).Replace('\u00a0', ' ');

    /// <summary>
    /// Saves while someone else changes a year's budget. Their change isn't committed when the save starts, so the save finds
    /// the budget as it was and has to wait.
    /// </summary>
    public static async Task<HttpResponseMessage> WhileABudgetChangesAsync(IServiceProvider services, int year, Func<Task<HttpResponseMessage>> save)
    {
        string connection = services.GetRequiredService<IConfiguration>().GetConnectionString("menlo")!;
        await using NpgsqlConnection other = new(connection);
        await other.OpenAsync(Cancellation);
        await using NpgsqlTransaction transaction = await other.BeginTransactionAsync(Cancellation);
        await using (NpgsqlCommand change = new($"UPDATE budget.budgets SET modified_at = now() WHERE year = {year}", other, transaction))
        {
            (await change.ExecuteNonQueryAsync(Cancellation)).ShouldBe(1);
        }

        Task<HttpResponseMessage> saving = save();
        await using NpgsqlConnection watch = new(connection);
        await watch.OpenAsync(Cancellation);
        await using NpgsqlCommand waiting = new($"SELECT EXISTS (SELECT 1 FROM pg_stat_activity WHERE {other.ProcessID} = ANY (pg_blocking_pids(pid)))", watch);
        while (await waiting.ExecuteScalarAsync(Cancellation) is not true)
        {
            saving.IsCompleted.ShouldBeFalse();
            await Task.Delay(20, Cancellation);
        }

        await transaction.CommitAsync(Cancellation);
        return await saving;
    }
}
