using Menlo.Lib.GlobalVariables.Enums;
using Menlo.Lib.GlobalVariables.ValueObjects;
using System.Text.Json;

namespace Menlo.Lib.GlobalVariables.Entities;

/// <summary>
/// A global variable's value as the JSON it is kept as. The JSON holds only the value: its kind, kept beside it, says
/// which type it is.
/// </summary>
internal static class GlobalVariableJson
{
    /// <summary>Writes a value.</summary>
    public static string Write(GlobalVariable value) => value switch
    {
        InterestRate rate => JsonSerializer.Serialize(rate, JsonSerializerOptions.Web),
        InflationRate rate => JsonSerializer.Serialize(rate, JsonSerializerOptions.Web),
        SalaryIncrease increase => JsonSerializer.Serialize(increase, JsonSerializerOptions.Web)
    };

    /// <summary>Reads a value of a kind.</summary>
    // No arm for a number that isn't a kind: CS8509 then makes a new kind without an arm an error
#pragma warning disable CS8524
    public static GlobalVariable Read(GlobalVariableKind kind, string json) => kind switch
    {
        GlobalVariableKind.InterestRate => Read<InterestRate>(json),
        GlobalVariableKind.InflationRate => Read<InflationRate>(json),
        GlobalVariableKind.SalaryIncrease => Read<SalaryIncrease>(json)
    };
#pragma warning restore CS8524

    private static T Read<T>(string json) =>
        JsonSerializer.Deserialize<T>(json, JsonSerializerOptions.Web)
        ?? throw new JsonException($"A stored {typeof(T).Name} is empty.");
}
