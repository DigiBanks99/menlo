using System.Text.Json.Serialization;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// How a budget line's actuals are judged against its plan.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LineType
{
    /// <summary>An actual that should match its plan every month, such as a levy.</summary>
    Fixed = 1,

    /// <summary>A monthly allowance that actuals swing around, such as fuel.</summary>
    Variable = 2,

    /// <summary>An annual amount with unknown timing.</summary>
    Provision = 3,

    /// <summary>Amounts planned only in known months, such as a yearly service.</summary>
    Event = 4
}
