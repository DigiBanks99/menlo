using Menlo.Lib.Budget;
using Shouldly;
using System.Text.Json;

namespace Menlo.Lib.Tests.Budget;

/// <summary>
/// The variance band as a value: its names, its severity and how it is sent as JSON.
/// </summary>
public sealed class VarianceBandTests
{
    [Test]
    [Arguments(nameof(VarianceBand.NotKnown), 0)]
    [Arguments(nameof(VarianceBand.OnPlan), 0)]
    [Arguments(nameof(VarianceBand.Better), 0)]
    [Arguments(nameof(VarianceBand.Worse), 1)]
    [Arguments(nameof(VarianceBand.WellWorse), 2)]
    public void EachBandHasANameAndASeverity(string name, int severity)
    {
        VarianceBand band = VarianceBand.Parse(name);

        band.Name.ShouldBe(name);
        band.Severity.ShouldBe(severity);
        band.IsFine.ShouldBe(severity == 0);
    }

    [Test]
    public void EveryFineBandIsFineAndNeitherWorseNorWellWorseIs()
    {
        VarianceBand[] fine = [VarianceBand.NotKnown, VarianceBand.OnPlan, VarianceBand.Better];

        fine.ShouldAllBe(band => band.IsFine);
        VarianceBand.Worse.IsFine.ShouldBeFalse();
        VarianceBand.WellWorse.IsFine.ShouldBeFalse();
    }

    [Test]
    public void FineBandsAreNeverWorseThanEachOther()
    {
        VarianceBand[] fine = [VarianceBand.NotKnown, VarianceBand.OnPlan, VarianceBand.Better];

        foreach (VarianceBand from in fine)
        {
            foreach (VarianceBand to in fine)
            {
                to.IsWorseThan(from).ShouldBeFalse($"{from} to {to}");
            }
        }
    }

    [Test]
    [Arguments(nameof(VarianceBand.NotKnown), nameof(VarianceBand.Worse), true)]
    [Arguments(nameof(VarianceBand.OnPlan), nameof(VarianceBand.Worse), true)]
    [Arguments(nameof(VarianceBand.Better), nameof(VarianceBand.WellWorse), true)]
    [Arguments(nameof(VarianceBand.Worse), nameof(VarianceBand.WellWorse), true)]
    [Arguments(nameof(VarianceBand.WellWorse), nameof(VarianceBand.Worse), false)]
    [Arguments(nameof(VarianceBand.Worse), nameof(VarianceBand.Worse), false)]
    [Arguments(nameof(VarianceBand.Worse), nameof(VarianceBand.OnPlan), false)]
    public void ABandIsWorseOnlyWhenItsSeverityIsHigher(string from, string to, bool expected) =>
        VarianceBand.Parse(to).IsWorseThan(VarianceBand.Parse(from)).ShouldBe(expected);

    [Test]
    public void BandsAreEqualByName()
    {
        VarianceBand.Parse("OnPlan").ShouldBe(VarianceBand.OnPlan);
        (VarianceBand.OnPlan == VarianceBand.Better).ShouldBeFalse();
        VarianceBand.OnPlan.GetHashCode().ShouldBe(VarianceBand.Parse("OnPlan").GetHashCode());
    }

    [Test]
    public void AnUnknownNameIsNotABand()
    {
        VarianceBand.TryParse("Terrible", out _).ShouldBeFalse();
        VarianceBand.TryParse("onplan", out _).ShouldBeFalse();
        VarianceBand.TryParse(null, out _).ShouldBeFalse();
        Should.Throw<FormatException>(() => VarianceBand.Parse("Terrible"));
    }

    [Test]
    [Arguments(nameof(VarianceBand.NotKnown))]
    [Arguments(nameof(VarianceBand.OnPlan))]
    [Arguments(nameof(VarianceBand.Better))]
    [Arguments(nameof(VarianceBand.Worse))]
    [Arguments(nameof(VarianceBand.WellWorse))]
    public void ABandIsSentAsItsNameAndReadBack(string name)
    {
        VarianceBand band = VarianceBand.Parse(name);

        string json = JsonSerializer.Serialize(band);

        json.ShouldBe($"\"{name}\"");
        JsonSerializer.Deserialize<VarianceBand>(json).ShouldBe(band);
    }

    [Test]
    public void ABandInsideAnObjectIsSentAsItsNameAndAMissingOneAsNull()
    {
        string json = JsonSerializer.Serialize(new Holder(VarianceBand.WellWorse, null), new JsonSerializerOptions(JsonSerializerDefaults.Web));

        json.ShouldBe("{\"band\":\"WellWorse\",\"other\":null}");
        JsonSerializer.Deserialize<Holder>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            .ShouldBe(new Holder(VarianceBand.WellWorse, null));
    }

    [Test]
    [Arguments("\"Terrible\"")]
    [Arguments("\"onplan\"")]
    [Arguments("2")]
    public void AnUnknownBandFailsToRead(string json) =>
        Should.Throw<JsonException>(() => JsonSerializer.Deserialize<VarianceBand>(json));

    [Test]
    public void ANamingPolicyChangesTheNameBothWays()
    {
        JsonSerializerOptions camelCase = new() { Converters = { new VarianceBandJsonConverter(JsonNamingPolicy.CamelCase) } };

        JsonSerializer.Serialize(VarianceBand.WellWorse, camelCase).ShouldBe("\"wellWorse\"");
        JsonSerializer.Deserialize<VarianceBand>("\"wellWorse\"", camelCase).ShouldBe(VarianceBand.WellWorse);
        Should.Throw<JsonException>(() => JsonSerializer.Deserialize<VarianceBand>("\"WellWorse\"", camelCase));
    }

    private sealed record Holder(VarianceBand Band, VarianceBand? Other);
}
