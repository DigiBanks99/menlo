using Menlo.Lib.Budget.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Infrastructure;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Application.Budget;

/// <summary>
/// The budget slice of the database: the household's budgets, one per calendar year, and its rental units, which
/// belong to the household rather than to a budget. A budget loads with its categories, which are changed only
/// through it.
/// </summary>
public interface IBudgetContext
{
    DbSet<BudgetAggregate> Budgets { get; }

    DbSet<RentalUnit> RentalUnits { get; }

    /// <summary>
    /// The payments: what the household paid, received or got back, each belonging to the budget of its date's year.
    /// </summary>
    DbSet<Payment> Payments { get; }

    /// <summary>
    /// The beneficiary tags: named stand-ins for people who don't sign in, shared by the lines of every budget.
    /// </summary>
    DbSet<BeneficiaryTag> BeneficiaryTags { get; }

    /// <summary>
    /// The database, for changes that must be saved together or not at all.
    /// </summary>
    DatabaseFacade Database { get; }

    /// <summary>
    /// The change tracker's entry for an entity, to read its shadow properties such as a budget's version.
    /// </summary>
    EntityEntry<TEntity> Entry<TEntity>(TEntity entity) where TEntity : class;

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
