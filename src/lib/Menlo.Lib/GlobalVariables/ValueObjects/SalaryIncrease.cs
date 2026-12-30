using CSharpFunctionalExtensions;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.GlobalVariables.Enums;
using Menlo.Lib.GlobalVariables.Errors;
using System.Text.Json.Serialization;

namespace Menlo.Lib.GlobalVariables.ValueObjects;

/// <summary>
/// For each member, the months of the year in which their salary goes up, and by how much. The months come back every year.
/// A member without an increase isn't in it.
/// </summary>
public sealed record SalaryIncrease : IGlobalVariable
{
    private SalaryIncrease(IEnumerable<MonthlyIncrease> increases) =>
        Increases = [.. increases.OrderBy(increase => increase.Member.Value).ThenBy(increase => increase.Month)];

    [JsonConstructor]
    private SalaryIncrease(Dictionary<Guid, Dictionary<int, decimal>> stored)
        : this(stored.SelectMany(member => member.Value.Select(increase =>
            MonthlyIncrease.Create(new UserId(member.Key), increase.Key, increase.Value).Value)))
    {
    }

    /// <inheritdoc />
    public static GlobalVariableKind Kind => GlobalVariableKind.SalaryIncrease;

    /// <summary>Gets every increase, with a member's own in the order of the months.</summary>
    [JsonIgnore]
    public IReadOnlyList<MonthlyIncrease> Increases { get; }

    // The JSON: for each member, the percentage of each month
    [JsonInclude]
    [JsonPropertyName("members")]
    private Dictionary<Guid, Dictionary<int, decimal>> Stored =>
        Increases
            .GroupBy(increase => increase.Member.Value)
            .ToDictionary(member => member.Key, member => member.ToDictionary(increase => increase.Month, increase => increase.Percent));

    /// <summary>
    /// Makes a salary increase from every member's increases.
    /// </summary>
    /// <param name="increases">The increases: at least one, and a month at most once for a member.</param>
    /// <returns>The salary increase, or why it isn't allowed.</returns>
    public static Result<SalaryIncrease, GlobalVariableError> Create(IReadOnlyCollection<MonthlyIncrease> increases)
    {
        if (increases.Count == 0)
        {
            return new NoIncreasesError();
        }

        return increases.GroupBy(increase => (increase.Member, increase.Month)).FirstOrDefault(same => same.Count() > 1) is { } twice
            ? new MonthTwiceError(twice.Key.Member, twice.Key.Month)
            : new SalaryIncrease(increases);
    }

    /// <summary>
    /// The percentage by which a member's salary goes up in a month.
    /// </summary>
    /// <param name="member">The member.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    /// <returns>The percentage, or <see langword="null"/> when the member has no increase in that month.</returns>
    public decimal? For(UserId member, int month) =>
        Increases.FirstOrDefault(increase => increase.Member == member && increase.Month == month)?.Percent;

    /// <summary>Whether the other one has the same increases.</summary>
    public bool Equals(SalaryIncrease? other) => other is not null && Increases.SequenceEqual(other.Increases);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        HashCode hash = new();
        foreach (MonthlyIncrease increase in Increases)
        {
            hash.Add(increase);
        }

        return hash.ToHashCode();
    }
}
