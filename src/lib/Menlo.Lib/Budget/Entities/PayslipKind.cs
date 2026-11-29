using System.Text.Json.Serialization;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// What a line of a payslip is, which decides how it counts towards taxable income and net pay.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PayslipKind
{
    /// <summary>Pay the member earns, such as a basic salary or a bonus.</summary>
    Earning = 1,

    /// <summary>A contribution the employer makes on the member's behalf, such as to a retirement fund.</summary>
    CompanyContribution = 2,

    /// <summary>A deduction taken before tax is worked out, such as the member's retirement contribution.</summary>
    DeductionBeforeTax = 3,

    /// <summary>Tax withheld from the pay.</summary>
    Tax = 4,

    /// <summary>A deduction taken after tax, such as a loan repayment.</summary>
    DeductionAfterTax = 5
}
