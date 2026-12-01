using Menlo.Lib.Budget.Entities;

namespace Menlo.Api.Budget;

/// <summary>
/// The body of <c>POST /api/budgets/{year}/triggers</c>: something expected to happen, and the month it is expected in.
/// </summary>
/// <param name="Name">The trigger's name, at most 90 characters.</param>
/// <param name="ExpectedMonth">The month, from 1 to 12, it is expected in. It can't be before the current month.</param>
public sealed record AddTriggerRequest(string? Name, int ExpectedMonth);

/// <summary>
/// The body of <c>PATCH /api/budgets/{year}/triggers/{id}</c>. A field left out keeps its value.
/// </summary>
/// <param name="Name">The new name, at most 90 characters.</param>
/// <param name="ExpectedMonth">The new month, from 1 to 12. It can't be before the current month.</param>
public sealed record UpdateTriggerRequest(string? Name, int? ExpectedMonth);

/// <summary>
/// A trigger.
/// </summary>
/// <param name="Id">The trigger's ID.</param>
/// <param name="Name">Its name.</param>
/// <param name="ExpectedMonth">The month, from 1 to 12, it is expected in.</param>
/// <param name="State">Whether it is still expected or has happened.</param>
public sealed record TriggerDto(Guid Id, string Name, int ExpectedMonth, TriggerState State);
