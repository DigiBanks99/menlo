using Menlo.AI.Analysis;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using System.Text.Json;

namespace Menlo.AI.Tests.Analysis;

public sealed class PreviousYearsToolTests
{
    [Test]
    public void TheToolOffersOneFunctionAndAnswersWithEachPreviousYearNearestFirst()
    {
        PreviousYearsTool tool = SetUp(2027, 2026, 2025);

        JsonElement answer = Parse(tool.PreviousYears("L1", 2));

        tool.Function.Name.ShouldBe("previous_years");
        answer.GetProperty("status").GetString().ShouldBe("ok");
        JsonElement[] years = [.. answer.GetProperty("years").EnumerateArray()];
        years.Select(y => y.GetProperty("year").GetInt32()).ShouldBe([2026, 2025]);
        JsonElement[] months = [.. years[0].GetProperty("months").EnumerateArray()];
        months.Length.ShouldBe(12);
        months[0].GetProperty("planned").GetDecimal().ShouldBe(1000m + 2026 - 2020);
        months[0].GetProperty("actual").GetDecimal().ShouldBe(900m);
    }

    [Test]
    public void AMonthWithNothingRecordedHasNoActualAndTheYearAskedAboutIsLeftOut()
    {
        PreviousYearsTool tool = SetUp(2027, 2026);

        JsonElement answer = Parse(tool.PreviousYears("L1"));

        JsonElement[] months = [.. answer.GetProperty("years")[0].GetProperty("months").EnumerateArray()];
        months[1].TryGetProperty("actual", out _).ShouldBeFalse();
        answer.GetProperty("years").GetArrayLength().ShouldBe(1);
    }

    [Test]
    public void ALineWithFewerYearsThanAskedSaysSo()
    {
        PreviousYearsTool tool = SetUp(2027, 2026);

        JsonElement answer = Parse(tool.PreviousYears("L1", 3));

        answer.GetProperty("status").GetString().ShouldBe("short");
        answer.GetProperty("message").GetString()!.ShouldContain("only 1 earlier year");
        answer.GetProperty("years").GetArrayLength().ShouldBe(1);
    }

    [Test]
    public void ALineWithNoEarlierYearSaysSo()
    {
        PreviousYearsTool tool = SetUp(2027);

        JsonElement answer = Parse(tool.PreviousYears("L1", 3));

        answer.GetProperty("status").GetString().ShouldBe("noHistory");
        answer.GetProperty("years").GetArrayLength().ShouldBe(0);
    }

    [Test]
    public void ALineNotOfferedOrAnEmptyRangeIsRefused()
    {
        PreviousYearsTool tool = SetUp(2027, 2026);

        Parse(tool.PreviousYears("L9", 1)).GetProperty("status").GetString().ShouldBe("unknownLine");
        Parse(tool.PreviousYears("L1", 0)).GetProperty("status").GetString().ShouldBe("invalid");
    }

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    private static PreviousYearsTool SetUp(params int[] years)
    {
        LineHistory history = new([.. years.Select(Year)]);
        return new PreviousYearsTool(new Dictionary<string, LineHistory> { ["L1"] = history });
    }

    private static LineYear Year(int year) => new(
        year,
        LineId.NewId(),
        "Groceries",
        [.. Enumerable.Range(1, 12).Select(m => new LineMonth(
            m,
            Money.Create(1000m + year - 2020, "ZAR").Value,
            m == 2 ? null : Money.Create(900m, "ZAR").Value))]);
}
