using System.Text.Json.Serialization;

namespace Menlo.Lib.Purchases.Enums;

/// <summary>
/// Where Menlo learned what was bought.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PurchaseSource
{
    /// <summary>A receipt that a member saved as a payment.</summary>
    Receipt = 1
}
