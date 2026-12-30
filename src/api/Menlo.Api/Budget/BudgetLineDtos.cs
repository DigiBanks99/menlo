using Menlo.Lib.Budget.Entities;
using System.Text.Json.Serialization;

namespace Menlo.Api.Budget;

/// <summary>
/// The body of <c>POST /api/budgets/{year}/lines</c>: the new line.
/// </summary>
/// <param name="CategoryId">The ID of the lowest-level category the line sits in.</param>
/// <param name="Name">The line's name.</param>
/// <param name="Direction">Whether the line is <c>income</c> or an <c>expense</c>.</param>
/// <param name="LineType">How the line is judged: <c>fixed</c>, <c>variable</c>, <c>provision</c> or <c>event</c>.</param>
/// <param name="Payers">The members who pay for it, with shares that are whole percentages adding to 100.</param>
/// <param name="Beneficiary">Who the line is for.</param>
/// <param name="CanBeCut">Whether the agent may suggest cutting the line. Off when left out.</param>
/// <param name="RentalUnitId">The ID of the rental unit an income line is utility recovery for, if it is one.</param>
/// <param name="PayslipId">The ID of the payslip the line is part of, when it is a payslip line. Then
/// <paramref name="PayslipKind"/> is needed too, and <paramref name="Payers"/> and <paramref name="Beneficiary"/> may be
/// left out: they default to the payslip's owner.</param>
/// <param name="PayslipKind">What the line is on its payslip: <c>earning</c>, <c>companyContribution</c>,
/// <c>deductionBeforeTax</c>, <c>tax</c> or <c>deductionAfterTax</c>.</param>
/// <param name="IsTaxed">Whether a company contribution is taxed, which makes it part of the payslip's taxable income.
/// On when left out.</param>
public sealed record AddLineRequest(
    Guid CategoryId,
    string? Name,
    LineDirection? Direction,
    LineType? LineType,
    IReadOnlyList<PayerDto>? Payers,
    BeneficiaryDto? Beneficiary,
    bool CanBeCut = false,
    Guid? RentalUnitId = null,
    Guid? PayslipId = null,
    PayslipKind? PayslipKind = null,
    bool IsTaxed = true);

/// <summary>
/// A member who pays for a line, and the share they pay.
/// </summary>
/// <param name="UserId">The member's ID, from <c>GET /api/members</c>.</param>
/// <param name="Percent">The share they pay, a whole percentage from 1 to 100.</param>
public sealed record PayerDto(Guid UserId, int Percent);

/// <summary>
/// Who a line is for: exactly one of a member, a beneficiary tag or the household.
/// </summary>
/// <param name="MemberId">The member's ID, when the line is for a member.</param>
/// <param name="TagId">The beneficiary tag's ID, when the line is for someone a tag names.</param>
/// <param name="Household">Whether the line is for the household as a whole.</param>
public sealed record BeneficiaryDto(Guid? MemberId = null, Guid? TagId = null, bool Household = false);

/// <summary>
/// A budget line.
/// </summary>
/// <param name="Id">The line's ID.</param>
/// <param name="CategoryId">The ID of the category it sits in.</param>
/// <param name="Name">Its name.</param>
/// <param name="Direction">Whether it is income or an expense.</param>
/// <param name="LineType">How it is judged.</param>
/// <param name="Payers">Who pays for it, with their shares.</param>
/// <param name="Beneficiary">Who it is for.</param>
/// <param name="CanBeCut">Whether the agent may suggest cutting it.</param>
/// <param name="RentalUnitId">The rental unit it is utility recovery for, when it is an income line tied to one.</param>
/// <param name="PayslipId">The ID of the payslip it is part of, or <see langword="null"/>.</param>
/// <param name="PayslipKind">What it is on its payslip, or <see langword="null"/> when it isn't a payslip line.</param>
/// <param name="TakesPayments">Whether payments can be split across it. A payslip line takes none.</param>
/// <param name="RentalShares">The rental units' shares of it, by dated change, earliest month first. Only an expense
/// line has any.</param>
/// <param name="PayerChanges">Changes of who pays, each from a month onwards, earliest month first. A month before
/// the first is paid by <paramref name="Payers"/>.</param>
/// <param name="TriggeredPayers">Who pays from a trigger's month, in the order they were added.</param>
/// <param name="TriggeredRentalShares">The rental units' shares that start in a trigger's month, in the order they were
/// added. Only an expense line has any.</param>
/// <param name="Percentage">What the line plans as a percentage of its base each month, or <see langword="null"/>
/// when it plans typed amounts.</param>
/// <param name="IsTaxed">Whether it is taxed, when it is a company contribution on a payslip.</param>
public sealed record LineDto(
    Guid Id,
    Guid CategoryId,
    string Name,
    LineDirection Direction,
    LineType LineType,
    IReadOnlyList<PayerDto> Payers,
    BeneficiaryDto Beneficiary,
    bool CanBeCut,
    Guid? RentalUnitId = null,
    Guid? PayslipId = null,
    PayslipKind? PayslipKind = null,
    bool TakesPayments = true,
    IReadOnlyList<LineRentalShareDto>? RentalShares = null,
    IReadOnlyList<LinePayersDto>? PayerChanges = null,
    IReadOnlyList<TriggeredPayersDto>? TriggeredPayers = null,
    IReadOnlyList<TriggeredRentalShareDto>? TriggeredRentalShares = null,
    PercentageDto? Percentage = null,
    bool IsTaxed = true);

/// <summary>
/// A line's percentage: the rate of its base it plans each month.
/// </summary>
/// <param name="Rate">The rate, from 0 to 100 with up to four decimals.</param>
/// <param name="BaseLineId">The line it follows, or <see langword="null"/> when it follows a payslip's gross.</param>
/// <param name="BasePayslipId">The payslip whose gross pay it follows, or <see langword="null"/> when it follows a line.</param>
/// <param name="BaseName">The base's name: the line's name, or "&lt;payslip&gt; gross".</param>
public sealed record PercentageDto(
    decimal Rate,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? BaseLineId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? BasePayslipId,
    string BaseName);

/// <summary>
/// Who pays for a line from a month onwards.
/// </summary>
/// <param name="FromMonth">The month, from 1 to 12, the split starts in.</param>
/// <param name="Payers">The payers and their shares.</param>
public sealed record LinePayersDto(int FromMonth, IReadOnlyList<PayerDto> Payers);

/// <summary>
/// A rental unit's share of a line, from a month onwards.
/// </summary>
/// <param name="RentalUnitId">The rental unit's ID.</param>
/// <param name="FromMonth">The month, from 1 to 12, the share starts in.</param>
/// <param name="Percent">The percentage of the line that belongs to the rental unit.</param>
public sealed record LineRentalShareDto(Guid RentalUnitId, int FromMonth, decimal Percent);

/// <summary>
/// The body of <c>PATCH /api/budgets/{year}/lines/{lineId}</c>: what to change about a line. A value left out leaves
/// that part as it is. A line's direction can't be changed.
/// </summary>
/// <param name="CategoryId">The ID of the lowest-level category to move the line to.</param>
/// <param name="Name">The line's new name.</param>
/// <param name="LineType">The line's new type: <c>fixed</c>, <c>variable</c>, <c>provision</c> or <c>event</c>.</param>
/// <param name="Payers">The line's new payers, replacing the old ones.</param>
/// <param name="Beneficiary">Who the line is now for.</param>
/// <param name="CanBeCut">Whether the agent may suggest cutting the line.</param>
/// <param name="PayslipId">The ID of the payslip to make the line part of. Then <paramref name="PayslipKind"/> is needed
/// too, and the line takes no payments. A line can join a payslip but can't leave it or move to another one: remove it
/// and add it again.</param>
/// <param name="PayslipKind">What the line is on its payslip: <c>earning</c>, <c>companyContribution</c>,
/// <c>deductionBeforeTax</c>, <c>tax</c> or <c>deductionAfterTax</c>.</param>
/// <param name="Percentage">The percentage the line plans of its base each month: <c>{ rate, baseLineId }</c> to follow a
/// line or <c>{ rate, basePayslipId }</c> to follow a payslip's gross, the rate from 0 to 100 with up to four decimals;
/// <see langword="null"/> to clear it. Left out, it stays.</param>
/// <param name="IsTaxed">Whether a company contribution is taxed.</param>
public sealed record EditLineRequest(
    Guid? CategoryId = null,
    string? Name = null,
    LineType? LineType = null,
    IReadOnlyList<PayerDto>? Payers = null,
    BeneficiaryDto? Beneficiary = null,
    bool? CanBeCut = null,
    Guid? PayslipId = null,
    PayslipKind? PayslipKind = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PercentageValue? Percentage = null,
    bool? IsTaxed = null);

/// <summary>
/// A household member: someone who has signed in, who can pay for a line or be its beneficiary.
/// </summary>
/// <param name="Id">The member's ID.</param>
/// <param name="DisplayName">The name they sign in with.</param>
public sealed record MemberDto(Guid Id, string DisplayName);

/// <summary>
/// The body of <c>POST /api/beneficiary-tags</c> and <c>PATCH /api/beneficiary-tags/{id}</c>: a tag's name.
/// </summary>
/// <param name="Name">The tag's name.</param>
public sealed record BeneficiaryTagRequest(string? Name);

/// <summary>
/// A beneficiary tag: a named stand-in for someone who doesn't sign in.
/// </summary>
/// <param name="Id">The tag's ID.</param>
/// <param name="Name">Its name.</param>
public sealed record BeneficiaryTagDto(Guid Id, string Name);

/// <summary>
/// What the budget page's percentage form needs for a line: what it can follow, and what it would plan.
/// </summary>
/// <param name="Choices">What the line can follow: each payslip's gross first, then every other line by category. The
/// line itself and any line that would make it follow itself through others are left out.</param>
/// <param name="Preview">What the line would plan from the draft percentage, or <see langword="null"/> when there is no
/// draft, it isn't a valid percentage for the line, or no month can still change.</param>
public sealed record PercentageFormDto(IReadOnlyList<PercentageChoiceDto> Choices, PercentagePreviewDto? Preview);

/// <summary>
/// Something a line can follow.
/// </summary>
/// <param name="BaseLineId">The line, or <see langword="null"/> when this is a payslip's gross.</param>
/// <param name="BasePayslipId">The payslip whose gross pay it is, or <see langword="null"/> when this is a line.</param>
/// <param name="Label">What to call it: "&lt;payslip&gt; gross", or "&lt;category&gt; &gt; &lt;line&gt;".</param>
public sealed record PercentageChoiceDto(Guid? BaseLineId, Guid? BasePayslipId, string Label);

/// <summary>
/// What a line would plan from a draft percentage.
/// </summary>
/// <param name="Month">The first month that can still change, from 1 to 12.</param>
/// <param name="Amount">What the line would plan in it, in rand.</param>
/// <param name="BaseName">The name of what it would follow.</param>
public sealed record PercentagePreviewDto(int Month, decimal Amount, string BaseName);
