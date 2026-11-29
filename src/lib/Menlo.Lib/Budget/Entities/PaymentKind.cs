using System.Text.Json.Serialization;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// What a payment is: money the household paid out, money it received, or money it got back.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PaymentKind
{
    /// <summary>Money paid out, on an expense line.</summary>
    ExpensePayment = 1,

    /// <summary>Money received, on an income line.</summary>
    IncomePayment = 2,

    /// <summary>Money paid back to the household, on an expense line. It lowers that line's actual.</summary>
    Refund = 3
}
