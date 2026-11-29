using System.Text.Json.Serialization;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// Whether a budget line is money the household earns or money it spends.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LineDirection
{
    /// <summary>Money in, such as a salary.</summary>
    Income = 1,

    /// <summary>Money out, such as water.</summary>
    Expense = 2
}
