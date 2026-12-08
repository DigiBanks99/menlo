using Menlo.Lib.Budget.Entities;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Menlo.Lib.Budget;

/// <summary>
/// How an actual compares with its plan, which sets the colour it is shown in. Each band has a name, which is what is
/// stored and sent as JSON, and a severity: <see cref="NotKnown"/>, <see cref="OnPlan"/> and <see cref="Better"/> are
/// all fine, <see cref="Worse"/> is above fine and <see cref="WellWorse"/> is above <see cref="Worse"/>.
/// </summary>
[JsonConverter(typeof(VarianceBandJsonConverter))]
public sealed class VarianceBand : IEquatable<VarianceBand>
{
    /// <summary>The severity of every band that is fine.</summary>
    public const int FineSeverity = 0;

    /// <summary>Grey: nothing is known yet, or the month is still open.</summary>
    public static readonly VarianceBand NotKnown = new(nameof(NotKnown), FineSeverity);

    /// <summary>Green: within the on-plan band.</summary>
    public static readonly VarianceBand OnPlan = new(nameof(OnPlan), FineSeverity);

    /// <summary>Blue: beyond the on-plan band the right way, under on an expense or over on income.</summary>
    public static readonly VarianceBand Better = new(nameof(Better), FineSeverity);

    /// <summary>Amber: beyond the on-plan band the wrong way.</summary>
    public static readonly VarianceBand Worse = new(nameof(Worse), FineSeverity + 1);

    /// <summary>Red: more than 20% and at least R500 the wrong way.</summary>
    public static readonly VarianceBand WellWorse = new(nameof(WellWorse), FineSeverity + 2);

    /// <summary>Every known band.</summary>
    public static IReadOnlyList<VarianceBand> All { get; } = [NotKnown, OnPlan, Better, Worse, WellWorse];

    private VarianceBand(string name, int severity)
    {
        Name = name;
        Severity = severity;
    }

    /// <summary>The name of the band, as it is stored and sent.</summary>
    public string Name { get; }

    /// <summary>How bad the band is: 0 is fine, and a higher number is worse.</summary>
    public int Severity { get; }

    /// <summary>Whether the band is fine: not known, on plan or better.</summary>
    public bool IsFine => Severity == FineSeverity;

    /// <summary>
    /// Whether this band is worse than another, by severity only. Bands that are both fine are never worse than each
    /// other, so <see cref="OnPlan"/> to <see cref="Better"/> is not worse.
    /// </summary>
    /// <param name="other">The band to compare with.</param>
    public bool IsWorseThan(VarianceBand other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Severity > other.Severity;
    }

    /// <summary>Reads a band from its name.</summary>
    /// <param name="name">The name of a known band, with the same casing.</param>
    /// <exception cref="FormatException">The name is not a known band.</exception>
    public static VarianceBand Parse(string name) =>
        TryParse(name, out VarianceBand? band) ? band : throw new FormatException($"'{name}' is not a variance band.");

    /// <summary>Reads a band from its name, if it is a known one.</summary>
    /// <param name="name">The name of a known band, with the same casing.</param>
    /// <param name="band">The band, when the name is known.</param>
    public static bool TryParse(string? name, [NotNullWhen(true)] out VarianceBand? band)
    {
        band = All.FirstOrDefault(known => string.Equals(known.Name, name, StringComparison.Ordinal));
        return band is not null;
    }

    /// <inheritdoc />
    public bool Equals(VarianceBand? other) => other is not null && string.Equals(Name, other.Name, StringComparison.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is VarianceBand other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => Name.GetHashCode(StringComparison.Ordinal);

    /// <inheritdoc />
    public override string ToString() => Name;

    /// <summary>Whether two bands are the same band.</summary>
    public static bool operator ==(VarianceBand? left, VarianceBand? right) => left is null ? right is null : left.Equals(right);

    /// <summary>Whether two bands are different bands.</summary>
    public static bool operator !=(VarianceBand? left, VarianceBand? right) => !(left == right);
}

/// <summary>
/// Reads and writes a <see cref="VarianceBand"/> as its name, such as <c>"OnPlan"</c>. A name that is not a known band
/// fails to read. A naming policy changes how the name is written and read, as <see cref="JsonStringEnumConverter"/>
/// does for an enum, so a caller that sends enums in camel case can send bands the same way.
/// </summary>
public sealed class VarianceBandJsonConverter : JsonConverter<VarianceBand>
{
    private readonly JsonNamingPolicy? _namingPolicy;

    /// <summary>Writes and reads the names as they are.</summary>
    public VarianceBandJsonConverter()
    {
    }

    /// <summary>Writes and reads the names through a naming policy.</summary>
    /// <param name="namingPolicy">The policy to change each name with.</param>
    public VarianceBandJsonConverter(JsonNamingPolicy namingPolicy) => _namingPolicy = namingPolicy;

    /// <inheritdoc />
    public override VarianceBand Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("A variance band is a string.");
        }

        string? name = reader.GetString();
        return VarianceBand.All.FirstOrDefault(band => string.Equals(NameOf(band), name, StringComparison.Ordinal))
            ?? throw new JsonException($"'{name}' is not a variance band.");
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, VarianceBand value, JsonSerializerOptions options) =>
        writer.WriteStringValue(NameOf(value));

    private string NameOf(VarianceBand band) => _namingPolicy?.ConvertName(band.Name) ?? band.Name;
}

/// <summary>
/// The rules that put an actual in a <see cref="VarianceBand"/>. They are the same for every line type and for income
/// and expenses, with the direction flipped. The numbers are set here and nowhere else.
/// </summary>
public static class VarianceBands
{
    /// <summary>The share of the plan an actual can be off and still be on plan.</summary>
    public const decimal OnPlanShare = 0.05m;

    /// <summary>The amount in rand an actual can be off and still be on plan, when it is larger than the share.</summary>
    public const decimal OnPlanAmount = 50m;

    /// <summary>The share of the plan an actual must be worse by to be well worse.</summary>
    public const decimal WellWorseShare = 0.20m;

    /// <summary>The amount in rand an actual must be worse by, at least, to be well worse.</summary>
    public const decimal WellWorseAmount = 500m;

    /// <summary>
    /// Puts a recorded actual in a band against its plan.
    /// </summary>
    /// <param name="direction">Whether the line is income or an expense.</param>
    /// <param name="planned">What was planned.</param>
    /// <param name="actual">What was recorded.</param>
    public static VarianceBand Judge(LineDirection direction, decimal planned, decimal actual)
    {
        decimal difference = actual - planned;
        if (Math.Abs(difference) <= Math.Max(Math.Abs(planned) * OnPlanShare, OnPlanAmount))
        {
            return VarianceBand.OnPlan;
        }

        decimal worseBy = direction == LineDirection.Expense ? difference : -difference;
        if (worseBy < 0)
        {
            return VarianceBand.Better;
        }

        // Against a plan of R0 any amount is more than 20% of it
        bool overShare = worseBy > Math.Abs(planned) * WellWorseShare;
        return overShare && worseBy >= WellWorseAmount ? VarianceBand.WellWorse : VarianceBand.Worse;
    }

    /// <summary>
    /// Puts a recorded actual in the current month in a band. The month is still open, so only what is certain
    /// shows: an expense already over its plan is worse, and income that has met its plan is on plan. Anything else
    /// is not known yet.
    /// </summary>
    /// <param name="direction">Whether the line is income or an expense.</param>
    /// <param name="planned">What was planned.</param>
    /// <param name="actual">What has been recorded so far this month.</param>
    public static VarianceBand JudgeCurrentMonth(LineDirection direction, decimal planned, decimal actual)
    {
        VarianceBand band = Judge(direction, planned, actual);
        return direction switch
        {
            LineDirection.Expense when !band.IsFine => band,
            LineDirection.Income when actual >= planned => VarianceBand.OnPlan,
            _ => VarianceBand.NotKnown
        };
    }
}
