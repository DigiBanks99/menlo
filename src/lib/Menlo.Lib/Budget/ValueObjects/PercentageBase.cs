namespace Menlo.Lib.Budget.ValueObjects;

/// <summary>
/// What a percentage line follows: another line, or a payslip's gross pay. It is exactly one of the two.
/// </summary>
public sealed record PercentageBase
{
    private PercentageBase(LineId? lineId, PayslipId? payslipId)
    {
        LineId = lineId;
        PayslipId = payslipId;
    }

    /// <summary>Gets the line followed, or <see langword="null"/> when a payslip's gross is.</summary>
    public LineId? LineId { get; }

    /// <summary>Gets the payslip whose gross pay is followed, or <see langword="null"/> when a line is.</summary>
    public PayslipId? PayslipId { get; }

    /// <summary>Follows the amounts another line plans.</summary>
    public static PercentageBase OfLine(LineId lineId) => new(lineId, null);

    /// <summary>Follows a payslip's gross pay: what its earnings lines plan.</summary>
    public static PercentageBase OfPayslip(PayslipId payslipId) => new(null, payslipId);
}
