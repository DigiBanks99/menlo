using Menlo.Lib.Budget.Entities;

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
public sealed record AddLineRequest(
    Guid CategoryId,
    string? Name,
    LineDirection? Direction,
    LineType? LineType,
    IReadOnlyList<PayerDto>? Payers,
    BeneficiaryDto? Beneficiary,
    bool CanBeCut = false,
    Guid? RentalUnitId = null);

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
public sealed record LineDto(
    Guid Id,
    Guid CategoryId,
    string Name,
    LineDirection Direction,
    LineType LineType,
    IReadOnlyList<PayerDto> Payers,
    BeneficiaryDto Beneficiary,
    bool CanBeCut,
    Guid? RentalUnitId = null);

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
public sealed record EditLineRequest(
    Guid? CategoryId = null,
    string? Name = null,
    LineType? LineType = null,
    IReadOnlyList<PayerDto>? Payers = null,
    BeneficiaryDto? Beneficiary = null,
    bool? CanBeCut = null);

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
