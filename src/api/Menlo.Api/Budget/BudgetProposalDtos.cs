namespace Menlo.Api.Budget;

/// <summary>
/// The body of <c>POST /api/budgets/{year}/proposals</c>: a new, empty proposal.
/// </summary>
/// <param name="Name">The proposal's name, at most 90 characters.</param>
public sealed record CreateProposalRequest(string? Name);

/// <summary>
/// The body of <c>PATCH /api/budgets/{year}/proposals/{id}</c>.
/// </summary>
/// <param name="Name">The new name, at most 90 characters.</param>
public sealed record RenameProposalRequest(string? Name);

/// <summary>
/// A proposal.
/// </summary>
/// <param name="Id">The proposal's ID.</param>
/// <param name="Name">Its name.</param>
public sealed record ProposalDto(Guid Id, string Name);
