using Menlo.Api.Tests.Fixtures;
using System.Text.Json;

namespace Menlo.Api.Tests.Mcp;

/// <summary>
/// The home loan tools, in January.
/// </summary>
public sealed partial class McpBudgetToolTests
{
    [Test]
    [NotInParallel(GlobalVariablesInTests.Key)]
    public async Task GivenNoHomeLoan_WhenReadingIt()
    {
        await using Session session = await StartWithARateAsync();
        (Guid _, Guid rent, Guid water) = await session.AddTwoLinesAsync();

        ToolResult read = await session.CallAsync("get_home_loan", new { year = session.Year });

        read.IsError.ShouldBeFalse(read.Text);
        read.Json.GetProperty("version").GetString().ShouldBe(await session.ReadVersionAsync());
        read.Json.GetProperty("loan").ValueKind.ShouldBe(JsonValueKind.Null);
        JsonElement setup = read.Json.GetProperty("setup");
        setup.GetProperty("months").EnumerateArray().Select(month => month.GetString()).ShouldBe([$"{session.Year - 1}-12", $"{session.Year}-01"]);
        JsonElement rate = setup.GetProperty("rates").EnumerateArray().ShouldHaveSingleItem();
        rate.GetProperty("percent").GetDecimal().ShouldBe(10.5m);
        rate.GetProperty("countsFrom").GetString().ShouldBe($"{session.Year - 1}-06-01");
        setup.GetProperty("lines").EnumerateArray().Select(line => line.GetProperty("lineId").GetGuid()).ShouldBe([rent, water], ignoreOrder: true);
    }

    [Test]
    [NotInParallel(GlobalVariablesInTests.Key)]
    public async Task GivenOnlyWhatIsNeeded_WhenSettingUpTheHomeLoan()
    {
        await using Session session = await StartWithARateAsync();

        ToolResult set = await session.CallAsync("set_up_home_loan", Loan(session, await session.ReadVersionAsync()));
        ToolResult read = await session.CallAsync("get_home_loan", new { year = session.Year });
        ToolResult budget = await session.CallAsync("get_budget", new { year = session.Year });

        set.IsError.ShouldBeFalse(set.Text);
        JsonElement.DeepEquals(read.Json, set.Json).ShouldBeTrue(read.Text);
        JsonElement loan = set.Json.GetProperty("loan");
        loan.GetProperty("owed").GetString().ShouldBe("1000000.00");
        loan.GetProperty("owedAtEndOf").GetString().ShouldBe($"{session.Year - 1}-12");
        loan.GetProperty("rate").GetDecimal().ShouldBe(10.5m);
        loan.GetProperty("rateFrom").GetString().ShouldBe($"{session.Year - 1}-06-01");
        loan.GetProperty("repayment").GetString().ShouldBe("9983.80");
        loan.GetProperty("repaymentMonth").GetString().ShouldBe($"{session.Year}-01");
        loan.GetProperty("monthsLeft").GetInt32().ShouldBe(240);
        loan.GetProperty("lastMonth").GetString().ShouldBe($"{session.Year + 19}-12");
        JsonElement january = loan.GetProperty("months").EnumerateArray().First();
        loan.GetProperty("months").GetArrayLength().ShouldBe(12);
        january.GetProperty("month").GetString().ShouldBe($"{session.Year}-01");
        january.GetProperty("interest").GetString().ShouldBe("8917.81");
        january.GetProperty("capital").GetString().ShouldBe("1065.99");
        january.GetProperty("owedAtEnd").GetString().ShouldBe("998934.01");
        Dictionary<string, Guid> lines = LoanLines(set);
        lines.Keys.ShouldBe(["interest", "capital"]);
        session.Months(budget, lines["interest"])[0].ShouldBe(8917.81m);
        session.Months(budget, lines["capital"])[0].ShouldBe(1065.99m);
        set.Json.GetProperty("version").GetString().ShouldBe(budget.Json.GetProperty("version").GetString());
    }

    [Test]
    [NotInParallel(GlobalVariablesInTests.Key)]
    public async Task GivenLinesACategoryAndARentalUnit_WhenSettingUpTheHomeLoan()
    {
        await using Session session = await StartWithARateAsync();
        (Guid _, Guid rent, Guid _) = await session.AddTwoLinesAsync();
        ToolResult unit = await session.CallListAsync("add_rental_units", new[] { new { name = Unique("Cottage") } });

        ToolResult set = await session.CallAsync("set_up_home_loan", Loan(session, await session.ReadVersionAsync(), more: new()
        {
            ["lines"] = new object[]
            {
                new { kind = "interest", lineId = rent },
                new { kind = "extraPayments" },
                new { kind = "homeownersInsurance", amount = "300.00" },
                new { kind = "monthlyFee", amount = "69" }
            },
            ["categoryName"] = "Our bond",
            ["rentalUnitId"] = unit.Items.ShouldHaveSingleItem().GetProperty("id").GetGuid(),
            ["rentalPercent"] = 30
        }));
        ToolResult budget = await session.CallAsync("get_budget", new { year = session.Year });
        ToolResult totals = await session.CallAsync("get_totals", new { year = session.Year, rentalUnitId = unit.Items[0].GetProperty("id").GetGuid() });

        set.IsError.ShouldBeFalse(set.Text);
        Dictionary<string, Guid> lines = LoanLines(set);
        lines.Keys.ShouldBe(["interest", "capital", "extraPayments", "homeownersInsurance", "monthlyFee"]);
        lines["interest"].ShouldBe(rent);
        session.Months(budget, rent)[0].ShouldBe(8917.81m);
        session.Months(budget, lines["extraPayments"]).ShouldAllBe(amount => amount == 0m);
        session.Months(budget, lines["homeownersInsurance"]).ShouldAllBe(amount => amount == 300m);
        session.Months(budget, lines["monthlyFee"]).ShouldAllBe(amount => amount == 69m);
        budget.Json.GetProperty("categories").EnumerateArray().Select(category => category.GetProperty("name").GetString()).ShouldContain("Our bond");
        totals.Json.GetProperty("rentalUnits")[0].GetProperty("months")[0].GetProperty("expenses").GetString().ShouldBe("2765.34");
    }

    [Test]
    [NotInParallel(GlobalVariablesInTests.Key)]
    public async Task GivenAMissingOrStaleVersion_WhenChangingTheHomeLoan()
    {
        await using Session session = await StartWithARateAsync();
        string stale = await session.ReadVersionAsync();
        await session.AddTwoLinesAsync();

        ToolResult[] refused =
        [
            await session.CallAsync("set_up_home_loan", Loan(session, stale)),
            await session.CallAsync("set_up_home_loan", Loan(session, version: null)),
            await session.CallAsync("remove_home_loan", new { year = session.Year, version = stale }),
            await session.CallAsync("remove_home_loan", new { year = session.Year })
        ];

        refused.ShouldAllBe(result => result.IsError && result.Text.Contains("Budget.Changed"));
        await ItShouldHaveNoLoanAsync(session);
    }

    [Test]
    [NotInParallel(GlobalVariablesInTests.Key)]
    public async Task GivenWhatTheBudgetRefuses_WhenSettingUpTheHomeLoan()
    {
        await using Session session = await StartWithARateAsync();
        (Guid _, Guid _, Guid _) = await session.AddTwoLinesAsync();
        string version = await session.ReadVersionAsync();

        ToolResult noBudget = await session.CallAsync("set_up_home_loan", Loan(session, version, more: new() { ["year"] = TestYears.Next() }));
        ToolResult noLine = await session.CallAsync("set_up_home_loan", Loan(session, version, more: new()
        {
            ["lines"] = new[] { new { kind = "capital", lineId = Guid.NewGuid() } }
        }));
        await GlobalVariablesInTests.ClearAsync(session.Services);
        ToolResult noRate = await session.CallAsync("set_up_home_loan", Loan(session, version));

        noBudget.ShouldSatisfyAllConditions(r => r.IsError.ShouldBeTrue(), r => r.Text.ShouldContain("Budget.NotFound"));
        noLine.ShouldSatisfyAllConditions(r => r.IsError.ShouldBeTrue(), r => r.Text.ShouldContain("Budget."));
        noRate.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeTrue(),
            r => r.Text.ShouldContain("Budget.HomeLoanRateMissing"),
            r => r.Text.ShouldContain("in the Menlo app"));
        await ItShouldHaveNoLoanAsync(session);
        (await session.ReadVersionAsync()).ShouldBe(version);
    }

    [Test]
    [Arguments("owed", "\"a million\"", "owed: 'a million' isn't an amount")]
    [Arguments("owedAtEndOf", "\"December\"", "owedAtEndOf: 'December' isn't a month")]
    [Arguments("lines", """[{ "kind": "fee" }]""", "lines[0].kind: 'fee' isn't a kind of line")]
    [Arguments("lines", """[{ "kind": "monthlyFee" }, { "kind": "monthlyFee" }]""", "lines[1].kind: monthlyFee is in the list more than once")]
    [Arguments("lines", """[{ "kind": "monthlyFee", "amount": "R69" }]""", "lines[0].amount: 'R69' isn't an amount")]
    [Arguments("lines", """[{ "kind": "interest", "amount": "9000.00" }]""", "lines[0].amount: the loan works out the interest")]
    [Arguments("lines", """[{ "kind": "monthlyFee", "lineId": "7b0c4f0e-6f57-4bb8-9c0e-0f1a2b3c4d5e", "amount": "69.00" }]""", "lines[0] has a lineId and an amount")]
    [Arguments("lines", "[null]", "lines[0] is empty")]
    [Arguments("rentalPercent", "30", "rentalUnitId and rentalPercent go together")]
    public async Task GivenAnInputThatCannotBeRead_WhenSettingUpTheHomeLoan(string field, string value, string reason)
    {
        await using Session session = await Session.StartAsync(fixture, HomeLoanInTests.January);

        ToolResult refused = await session.CallAsync("set_up_home_loan", Loan(session, await session.ReadVersionAsync(), more: new()
        {
            [field] = JsonDocument.Parse(value).RootElement
        }));

        refused.IsError.ShouldBeTrue();
        refused.Text.ShouldContain(reason);
        await ItShouldHaveNoLoanAsync(session);
    }

    [Test]
    [NotInParallel(GlobalVariablesInTests.Key)]
    public async Task GivenAHomeLoan_WhenSettingUpAnotherAndRemovingIt()
    {
        await using Session session = await StartWithARateAsync();
        ToolResult set = await session.CallAsync("set_up_home_loan", Loan(session, await session.ReadVersionAsync()));
        string version = set.Json.GetProperty("version").GetString()!;
        Guid interest = LoanLines(set)["interest"];
        decimal[] before = session.Months(await session.CallAsync("get_budget", new { year = session.Year }), interest);

        ToolResult second = await session.CallAsync("set_up_home_loan", Loan(session, version));
        ToolResult removed = await session.CallAsync("remove_home_loan", new { year = session.Year, version });
        string after = removed.Json.GetProperty("version").GetString()!;
        ToolResult again = await session.CallAsync("remove_home_loan", new { year = session.Year, version = after });

        second.ShouldSatisfyAllConditions(r => r.IsError.ShouldBeTrue(), r => r.Text.ShouldContain("Budget.HomeLoanExists"));
        removed.ShouldSatisfyAllConditions(
            r => r.IsError.ShouldBeFalse(r.Text),
            r => r.Json.GetProperty("removed").GetBoolean().ShouldBeTrue(),
            r => r.Json.GetProperty("year").GetInt32().ShouldBe(session.Year));
        again.ShouldSatisfyAllConditions(r => r.IsError.ShouldBeTrue(), r => r.Text.ShouldContain("Budget.HomeLoanNotFound"));
        session.Months(await session.CallAsync("get_budget", new { year = session.Year }), interest).ShouldBe(before);
        await ItShouldHaveNoLoanAsync(session);
    }

    private async Task<Session> StartWithARateAsync()
    {
        Session session = await Session.StartAsync(fixture, HomeLoanInTests.January);
        await GlobalVariablesInTests.ClearAsync(session.Services);
        await GlobalVariablesInTests.AddInterestAsync(session.Services, 10.5m, new DateOnly(session.Year - 1, 6, 1));

        return session;
    }

    /// <summary>R1 000 000.00 owed at the end of last December, 240 months left, and the member pays.</summary>
    private static Dictionary<string, object?> Loan(Session session, string? version, Dictionary<string, object?>? more = null)
    {
        Dictionary<string, object?> arguments = new()
        {
            ["year"] = session.Year,
            ["version"] = version,
            ["owed"] = "1000000.00",
            ["owedAtEndOf"] = $"{session.Year - 1}-12",
            ["monthsLeft"] = 240,
            ["payers"] = Payers(session.Member.Id.Value, 100)
        };
        foreach ((string name, object? value) in more ?? [])
        {
            arguments[name] = value;
        }

        return arguments;
    }

    private static Dictionary<string, Guid> LoanLines(ToolResult answer) => answer.Json.GetProperty("loan").GetProperty("lines").EnumerateArray()
        .ToDictionary(line => line.GetProperty("kind").GetString()!, line => line.GetProperty("lineId").GetGuid());

    private static async Task ItShouldHaveNoLoanAsync(Session session) =>
        (await session.CallAsync("get_home_loan", new { year = session.Year }))
            .Json.GetProperty("setup").ValueKind.ShouldBe(JsonValueKind.Object);
}
