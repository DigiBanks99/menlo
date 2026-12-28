using AngleSharp.Html.Dom;
using Menlo.Api.Tests.Fixtures;
using Menlo.Api.Tests.Receipts;
using Menlo.Api.Tests.Ui;
using Npgsql;
using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Menlo.Api.Tests.Statements;

/// <summary>
/// The agent's suggestions for new merchants, against PostgreSQL with the model server stubbed: the real worker, mapper
/// and gate run, and only the HTTP call to llama-server is replaced.
/// </summary>
[ClassDataSource<PostgresApiFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel(["Receipts", "Statements"])]
public sealed partial class StatementSuggestionTests(PostgresApiFixture fixture) : TestFixture
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    [Test]
    public async Task EachNewMerchantIsAskedAboutOnce()
    {
        ScriptedModel model = Answering(("Corner Shop", "Food / Groceries"), ("Acme Pay", "Pay / Salary"));
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture, model: model);
        await home.TypeInAsync(home.Transport, new DateOnly(home.Year, 1, 10), 30m, "bus stop");
        string url = await home.UploadAsync(home.Cheque()
            .Row("02 Mar", "Corner Shop 12", "250.00")
            .Row("03 Mar", "Bus Stop", "31.00")
            .Row("04 Mar", "CORNER SHOP 99", "60.00")
            .Row("05 Mar", "Mystery", "75.00")
            .Row("06 Mar", "Acme Pay", "9,000.00Cr"));

        await UntilAsync("Done");
        IHtmlDocument page = await home.PageAsync(url);

        ItShouldSendOnlyNames();
        ItShouldMarkWhatWasSuggested();
        ItShouldCountTheSuggestionsOnConfirm();

        void ItShouldSendOnlyNames()
        {
            model.SuggestingPrompts.Count.ShouldBe(2, "one call for money out and one for money in");
            string prompts = string.Join('\n', model.SuggestingPrompts);
            prompts.ShouldContain("Payments:\n1: Corner Shop 12\n2: Mystery\n");
            prompts.ShouldContain("Payments:\n1: Acme Pay\n");
            foreach (string secret in (string[])["250", "9000", "Test User", home.Year.ToString(System.Globalization.CultureInfo.InvariantCulture), "Bus Stop", "Mar"])
            {
                prompts.ShouldNotContain(secret);
            }

            model.SuggestingPrompts.Single(prompt => prompt.Contains("Acme Pay", StringComparison.Ordinal)).ShouldNotContain("Groceries");
        }

        void ItShouldMarkWhatWasSuggested()
        {
            SuggestedOf(page).ShouldBe(["Food · Groceries", null, "Food · Groceries", null, "Pay · Salary"]);
            StatementHousehold.OutcomesOf(page)[1].ShouldBe("Travel · Transport");
            page.FindByTestId("statement-suggesting").ShouldBeNull();
        }

        void ItShouldCountTheSuggestionsOnConfirm() =>
            page.ByTestId("statement-confirm").TextContent.Trim().ShouldBe("Record 4 payments, including 3 suggested lines");
    }

    [Test]
    public async Task ASuggestionIsAnEarlierChoiceOnceConfirmed()
    {
        ScriptedModel model = Answering(("Corner Shop", "Food / Groceries"), ("Garage", "Food / Groceries"));
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture, model: model);
        string first = await home.UploadAsync(home.Cheque().Row("02 Mar", "Corner Shop", "250.00").Row("03 Mar", "Garage", "60.00"));
        await UntilAsync("Done");

        HttpResponseMessage chosen = await home.ChooseAsync(first, 2, null, ("what", "payment"), ("split-target", $"line:{home.Transport}"));
        IHtmlDocument saved = await chosen.DocumentAsync();
        await home.ConfirmAsync(first);
        string second = await home.UploadAsync(home.Cheque("April").Row("02 Apr", "Corner Shop", "20.00").Row("03 Apr", "Garage", "70.00"));
        await UntilAsync("Done");

        saved.FindByTestId("statement-row-suggested").ShouldBeNull();
        saved.ByTestId("statement-confirm").TextContent.Trim().ShouldBe("Record 2 payments, including 1 suggested line");
        (await home.PaymentsAsync(home.Groceries)).Single().PaymentAmount.ShouldBe(250m);
        (await home.OutcomesAsync(second)).ShouldBe(["Food · Groceries", "Travel · Transport"]);
        model.SuggestingPrompts.Count.ShouldBe(1);
    }

    [Test]
    public async Task ThePageGetsSuggestionsWithoutLosingWhatTheMemberDoes()
    {
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ScriptedModel answering = Answering(("Corner Shop", "Food / Groceries"), ("Garage", "Food / Groceries"), ("Bakery", "Food / Groceries"));
        ScriptedModel model = new(_ => ScriptedModel.Says("{}"))
        {
            Suggests = async (call, prompt, cancellationToken) =>
            {
                asked.TrySetResult();
                await answer.Task.WaitAsync(Patience, cancellationToken);
                return await answering.Suggests!(call, prompt, cancellationToken);
            }
        };
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture, model: model, mappingTimeout: Patience);
        string url = await home.UploadAsync(home.Cheque()
            .Row("02 Mar", "Corner Shop", "250.00").Row("03 Mar", "Garage", "60.00").Row("04 Mar", "Bakery", "70.00"));
        await asked.Task.WaitAsync(Patience, Cancellation);

        IHtmlDocument looking = await home.PageAsync(url);
        await home.PutOnAsync(url, 2, home.Transport);
        IHtmlDocument chosen = await home.PageAsync(url);
        string Shown(IHtmlDocument page, string token) => $"{url}/suggestions?version={StatementHousehold.VersionOf(page)}&token={Uri.EscapeDataString(token)}&waiting=1";
        HttpResponseMessage nothingNew = await home.Client.HtmxAsync(
            HttpMethod.Get, Shown(chosen, chosen.QuerySelector("input[name='token']")!.GetAttribute("value")!));
        HttpResponseMessage otherBar = await home.Client.HtmxAsync(HttpMethod.Get, Shown(chosen, "older"));
        answer.SetResult();
        await UntilAsync("Done");

        // Row 3 is open in its form, so the page doesn't name it
        IHtmlDocument fresh = await (await home.Client.HtmxAsync(
            HttpMethod.Get, $"{url}/suggestions?version={StatementHousehold.VersionOf(chosen)}&waiting=1&waiting=2")).DocumentAsync();
        HttpResponseMessage old = await home.Client.HtmxAsync(HttpMethod.Get, $"{url}/suggestions?version={StatementHousehold.VersionOf(looking)}&waiting=1");

        looking.ByTestId("statement-suggesting").TextContent.ShouldStartWith("Looking for likely lines.");
        looking.QuerySelectorAll("input[name='waiting']").Select(field => field.GetAttribute("value")).ShouldBe(["1", "2", "3"]);
        chosen.QuerySelectorAll("input[name='waiting']").Select(field => field.GetAttribute("value")).ShouldBe(["1", "3"]);
        fresh.QuerySelectorAll("[data-testid='statement-row']").Single().ShouldSatisfyAllConditions(
            row => row.Id.ShouldBe("statement-row-1"),
            row => row.GetAttribute("hx-swap-oob").ShouldBe("true"));
        fresh.ByTestId("statement-bar").GetAttribute("hx-swap-oob").ShouldBe("true");
        fresh.FindByTestId("statement-suggesting").ShouldBeNull();
        old.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        nothingNew.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await otherBar.DocumentAsync()).ByTestId("statement-bar").GetAttribute("hx-swap-oob").ShouldBe("true");
        (await home.Client.HtmxAsync(HttpMethod.Get, $"/statements/{Guid.NewGuid()}/suggestions")).Headers.Contains("HX-Location").ShouldBeTrue();
        IHtmlDocument page = await home.PageAsync(url);
        StatementHousehold.OutcomesOf(page).ShouldBe([null, "Travel · Transport", null]);
        SuggestedOf(page).ShouldBe(["Food · Groceries", null, "Food · Groceries"]);
    }

    [Test]
    public async Task WithTheModelDownTheStatementWaitsAndCanBeConfirmed()
    {
        bool isDown = true;
        ScriptedModel answering = Answering(("Garage", "Travel / Transport"));
        ScriptedModel model = new(_ => ScriptedModel.Says("{}"))
        {
            Suggests = (call, prompt, cancellationToken) => Volatile.Read(ref isDown)
                ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest))
                : answering.Suggests!(call, prompt, cancellationToken)
        };
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture, model: model);
        string url = await home.UploadAsync(home.Cheque().Row("02 Mar", "Corner Shop", "250.00").Row("03 Mar", "Garage", "60.00"));
        await UntilAsync(() => Task.FromResult(model.SuggestingPrompts.Count >= 2));

        string whileDown = await StateAsync();
        await home.PutOnAsync(url, 1, home.Groceries);
        await home.ConfirmAsync(url);
        Volatile.Write(ref isDown, false);
        await UntilAsync("Done");

        whileDown.ShouldBe("Waiting");
        (await home.PaymentsAsync(home.Groceries)).Count.ShouldBe(1);
        SuggestedOf(await home.PageAsync(url)).ShouldBe(["Travel · Transport"]);
    }

    [Test]
    public async Task TwoTimeoutsLeaveTheLinesEmpty()
    {
        ScriptedModel model = new(_ => ScriptedModel.Says("{}"))
        {
            Suggests = async (_, _, cancellationToken) =>
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
                throw new InvalidOperationException("The call is always cancelled.");
            }
        };
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture, model: model);
        string url = await home.UploadAsync(home.Cheque().Row("02 Mar", "Corner Shop", "250.00"));

        await UntilAsync("Failed");
        IHtmlDocument page = await home.PageAsync(url);

        model.SuggestingPrompts.Count.ShouldBe(2);
        SuggestedOf(page).ShouldBe([null]);
        page.ByTestId("statement-suggesting").TextContent.ShouldStartWith("Menlo ran out of time");
        page.ByTestId("statement-suggesting").HasAttribute("hx-get").ShouldBeFalse();
    }

    [Test]
    public async Task ABudgetWithNoLinesYetIsAskedAboutOnceItHasThem()
    {
        ScriptedModel model = Answering(("Corner Shop", "Food / Groceries"));
        await using StatementHousehold home = await StatementHousehold.StartAsync(fixture, withBudget: false, model: model);
        string url = await home.UploadAsync(home.Cheque().Row("02 Mar", "Corner Shop", "250.00"));

        await Task.Delay(TimeSpan.FromMilliseconds(500), Cancellation);
        IHtmlDocument waiting = await home.PageAsync(url);
        int asked = model.SuggestingPrompts.Count;
        await home.AddBudgetAsync();
        await UntilAsync("Done");

        asked.ShouldBe(0);
        waiting.FindByTestId("statement-suggesting").ShouldBeNull("it waits for the budget, not for the agent");

        // The first line added may be offered before the rest are there, so only that it was asked is certain
        model.SuggestingPrompts.Count.ShouldBe(1);
        (await home.PageAsync(url)).FindByTestId("statement-suggesting").ShouldBeNull();
    }

    // Answers as a model that knows some merchants: each payment that starts with a name goes on the line with that path
    private static ScriptedModel Answering(params (string Merchant, string Path)[] knows) => new(_ => ScriptedModel.Says("{}"))
    {
        Suggests = (_, prompt, _) =>
        {
            string[] halves = prompt.Split("Payments:\n");
            Dictionary<string, string> keys = Option().Matches(halves[0]).ToDictionary(option => option.Groups["path"].Value, option => option.Groups["key"].Value);
            JsonArray answers =
            [
                .. Asked().Matches(halves[1]).Select(asked => (JsonNode)new JsonObject
                {
                    ["merchant"] = int.Parse(asked.Groups["number"].Value, System.Globalization.CultureInfo.InvariantCulture),
                    ["line"] = knows.FirstOrDefault(known => asked.Groups["name"].Value.StartsWith(known.Merchant, StringComparison.Ordinal)) is { Path: { } path }
                               && keys.TryGetValue(path, out string? key) ? key : "unsorted"
                })
            ];

            return ScriptedModel.Says(new JsonObject { ["merchants"] = answers }.ToJsonString());
        }
    };

    [GeneratedRegex("^(?<key>L[0-9]+): (?<path>.+)$", RegexOptions.Multiline)]
    private static partial Regex Option();

    [GeneratedRegex("^(?<number>[0-9]+): (?<name>.+)$", RegexOptions.Multiline)]
    private static partial Regex Asked();

    // The line picked in each row that has the badge
    private static string?[] SuggestedOf(IHtmlDocument page) =>
    [
        .. page.QuerySelectorAll("[data-testid='statement-row']").Select(row => row.QuerySelector("[data-testid='statement-row-suggested']") is null
            ? null
            : row.QuerySelector("[data-testid='statement-row-line'] option[selected]")!.TextContent)
    ];

    private Task UntilAsync(string state) => UntilAsync(async () => await StateAsync() == state);

    private static async Task UntilAsync(Func<Task<bool>> isSo)
    {
        using CancellationTokenSource patience = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        patience.CancelAfter(Patience);
        while (!await isSo())
        {
            await Task.Delay(TimeSpan.FromMilliseconds(25), patience.Token);
        }
    }

    // Where the agent is with the statement uploaded last
    private async Task<string> StateAsync()
    {
        await using NpgsqlConnection connection = new(fixture.ConnectionString);
        await connection.OpenAsync(Cancellation);
        await using NpgsqlCommand state = connection.CreateCommand();
        state.CommandText = "SELECT suggestions FROM financial.statements ORDER BY uploaded_at DESC LIMIT 1";
        return (string)(await state.ExecuteScalarAsync(Cancellation))!;
    }
}
