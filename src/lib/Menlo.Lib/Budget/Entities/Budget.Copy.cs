using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// Year copy: next year's budget, made from this one.
/// </summary>
public sealed partial class Budget
{
    /// <summary>
    /// Makes next year's budget from this one. It has the same categories, set up where these are, and the same lines,
    /// each pointing back at the line it came from. A line's baseline is its December baseline here, with every dated
    /// change applied, from January, and all twelve months are planned at it: next year is entirely open. Payslips
    /// carry with their lines. Overrides and actuals stay behind. This budget doesn't change. Whether next year
    /// already has a budget is checked where budgets are stored, since one budget can't see the others.
    /// </summary>
    /// <returns>Next year's budget, or why it can't be made: next year isn't a budget year.</returns>
    public Result<Budget, BudgetError> CopyToNextYear()
    {
        Result<Budget, BudgetError> created = Create(Year + 1);
        if (created.IsFailure)
        {
            return created.Error;
        }

        Budget next = created.Value;

        // Top-level categories first, so a subcategory's parent has its copy when the subcategory is copied
        Dictionary<CategoryId, CategoryId> categories = [];
        foreach (Category category in _categories.OrderBy(c => c.IsTopLevel ? 0 : 1))
        {
            CategoryId? parentId = category.ParentId is { } parent ? categories[parent] : null;
            Category copy = category.CopyToNextYear(next.Id, parentId);
            next._categories.Add(copy);
            categories[category.Id] = copy.Id;
        }

        // A payslip points at its net pay, and its other lines point at it: net pay is copied first, then the
        // payslips, then the lines that are on them
        Dictionary<LineId, Line> lines = [];
        HashSet<LineId> netPays = [.. _payslips.Select(p => p.NetPayLineId)];
        foreach (Line line in _lines.Where(l => netPays.Contains(l.Id)))
        {
            lines[line.Id] = line.CopyToNextYear(next.Id, categories[line.CategoryId], payslipId: null);
        }

        Dictionary<PayslipId, PayslipId> payslips = [];
        foreach (Payslip payslip in _payslips)
        {
            Payslip copy = Payslip.Create(next.Id, payslip.OwnerId, payslip.Name, lines[payslip.NetPayLineId].Id);
            next._payslips.Add(copy);
            payslips[payslip.Id] = copy.Id;
        }

        foreach (Line line in _lines.Where(l => !netPays.Contains(l.Id)))
        {
            PayslipId? payslipId = line.PayslipId is { } id ? payslips[id] : null;
            lines[line.Id] = line.CopyToNextYear(next.Id, categories[line.CategoryId], payslipId);
        }

        // In the order this budget holds them
        next._lines.AddRange(_lines.Select(line => lines[line.Id]));
        next.AddDomainEvent(new BudgetCopiedEvent(next.Id, next.Year, Id));

        return next;
    }
}
