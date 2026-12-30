using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Application.Budget;

/// <summary>
/// Makes a change to anything in a budget a change to the budget. The budget row carries the only concurrency token
/// (<see cref="Menlo.Application.Budget.EntityConfigurations.BudgetEntityTypeConfiguration.VersionProperty"/>), and the
/// categories, lines, payslips, home loan, triggers, proposals and suggestions beneath it carry none. So when a save
/// changes one of them, this writes the budget's row too, which moves the token and makes a save that loaded the budget
/// before that refuse.
/// </summary>
/// <remarks>It must run before the auditing interceptor, so the budget's own audit stamp follows the write.</remarks>
internal sealed class BudgetVersionInterceptor : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Touch(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Touch(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private static void Touch(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        ChangeTracker tracker = context.ChangeTracker;
        List<EntityEntry> changed = [.. tracker.Entries().Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)];
        if (changed.Count == 0)
        {
            return;
        }

        BudgetLookup lookup = new(tracker);
        HashSet<BudgetId> touched = [];
        foreach (EntityEntry entry in changed)
        {
            if (lookup.BudgetOf(entry) is { } budgetId)
            {
                touched.Add(budgetId);
            }
        }

        foreach (EntityEntry<BudgetAggregate> entry in tracker.Entries<BudgetAggregate>())
        {
            if (entry.State == EntityState.Unchanged && touched.Contains(entry.Entity.Id))
            {
                // Writing a column writes the row, whatever it holds: the row's version moves
                entry.ComplexProperty(budget => budget.AuditInfo).Property(audit => audit.ModifiedAt).IsModified = true;
            }
        }
    }

    // Finds the budget a changed entry belongs to, through what the context tracks
    private sealed class BudgetLookup(ChangeTracker tracker)
    {
        private readonly Lazy<Dictionary<LineId, BudgetId>> _lines = new(() =>
            tracker.Entries<Line>().ToDictionary(entry => entry.Entity.Id, entry => entry.Entity.BudgetId));

        private readonly Lazy<Dictionary<PayslipId, BudgetId>> _payslips = new(() =>
            tracker.Entries<Payslip>().ToDictionary(entry => entry.Entity.Id, entry => entry.Entity.BudgetId));

        private readonly Lazy<Dictionary<ProposalId, BudgetId>> _proposals = new(() =>
            tracker.Entries<Proposal>().ToDictionary(entry => entry.Entity.Id, entry => entry.Entity.BudgetId));

        private readonly Lazy<Dictionary<ProposalChangeId, ProposalId>> _proposalChanges = new(() =>
            tracker.Entries<ProposalChange>().ToDictionary(entry => entry.Entity.Id, entry => entry.Entity.ProposalId));

        private readonly Lazy<Dictionary<HomeLoanId, BudgetId>> _homeLoans = new(() =>
            tracker.Entries<HomeLoan>().ToDictionary(entry => entry.Entity.Id, entry => entry.Entity.BudgetId));

        public BudgetId? BudgetOf(EntityEntry entry) => entry.Entity switch
        {
            Category category => category.BudgetId,
            Line line => line.BudgetId,
            Payslip payslip => payslip.BudgetId,
            HomeLoan loan => loan.BudgetId,
            Trigger trigger => trigger.BudgetId,
            FoldedTrigger folded => folded.BudgetId,
            FoldedProposalChange foldedChange => foldedChange.BudgetId,
            Proposal proposal => proposal.BudgetId,
            DismissedSuggestion dismissed => dismissed.BudgetId,
            ProposalChange change => BudgetOfProposal(change.ProposalId),
            _ => OwnedBy(entry)
        };

        // What a line, a payslip, a proposal change or the home loan owns: payers, amounts, changes, known taxes, rates and the like
        private BudgetId? OwnedBy(EntityEntry entry)
        {
            IForeignKey? ownership = entry.Metadata.FindOwnership();
            if (ownership is null)
            {
                return null;
            }

            object? ownerKey = entry.Property(ownership.Properties[0].Name).CurrentValue;
            return ownerKey switch
            {
                LineId lineId => _lines.Value.TryGetValue(lineId, out BudgetId lineBudget) ? lineBudget : null,
                HomeLoanId loanId => _homeLoans.Value.TryGetValue(loanId, out BudgetId loanBudget) ? loanBudget : null,
                PayslipId payslipId => _payslips.Value.TryGetValue(payslipId, out BudgetId payslipBudget) ? payslipBudget : null,
                ProposalChangeId changeId when _proposalChanges.Value.TryGetValue(changeId, out ProposalId proposalId) => BudgetOfProposal(proposalId),
                _ => null
            };
        }

        private BudgetId? BudgetOfProposal(ProposalId proposalId) =>
            _proposals.Value.TryGetValue(proposalId, out BudgetId budgetId) ? budgetId : null;
    }
}
