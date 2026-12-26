using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// The budget's payslips: each belongs to one member, and its lines are budget lines that carry a payslip kind.
/// </summary>
public sealed partial class Budget
{
    /// <summary>The name of the top-level category made for the net pay of the first payslip added without a category.</summary>
    public const string PayslipCategoryName = "Payslips";

    private const string NetPaySuffix = " net pay";

    private readonly List<Payslip> _payslips = [];

    /// <summary>
    /// Gets the budget's payslips, of every member.
    /// </summary>
    public IReadOnlyCollection<Payslip> Payslips => _payslips.AsReadOnly();

    /// <summary>
    /// Adds a payslip for a member, and its net pay: an income line, fixed to the member as payer and beneficiary,
    /// judged as a variable line. The net pay sits in the category given or, without one, with the net pay of the
    /// budget's other payslips. The first payslip added without a category goes in a top-level category called
    /// "Payslips", which is made when the budget has none. Whether the owner has signed in is stored elsewhere than
    /// the budget, so the caller says which members have.
    /// </summary>
    /// <param name="name">The payslip's name. Spaces around it are trimmed.</param>
    /// <param name="ownerId">The member the payslip belongs to.</param>
    /// <param name="members">The members, among those the payslip names, who have signed in.</param>
    /// <param name="categoryId">The lowest-level category the net pay sits in, or <see langword="null"/> for the
    /// category that holds the net pay of the most of the budget's payslips (on a tie, the one whose name comes first).
    /// With no payslips yet, that is the "Payslips" category; when that has subcategories, the net pay sits in its own
    /// "Payslips" subcategory, which is made when there is none.</param>
    /// <returns>The new payslip, or why it can't be added: its name is blank, too long or already one of its owner's payslips, its owner hasn't signed in,
    /// or the category given isn't in the budget or has subcategories.</returns>
    public Result<Payslip, BudgetError> AddPayslip(
        string? name,
        UserId ownerId,
        IReadOnlySet<UserId> members,
        CategoryId? categoryId = null)
    {
        if (!TextRule.TryTrim(name, Payslip.MaxNameLength, out string? trimmed))
        {
            return new InvalidPayslipNameError(name);
        }

        if (!members.Contains(ownerId))
        {
            return new PayslipOwnerNotAMemberError(ownerId);
        }

        if (IsPayslipNameTaken(ownerId, trimmed, except: null))
        {
            return new PayslipNameTakenError(trimmed);
        }

        Category category;
        if (categoryId is { } given)
        {
            Category? chosen = FindCategory(given);
            if (chosen is null)
            {
                return new CategoryNotFoundError(given);
            }

            if (!IsLowestLevel(chosen.Id))
            {
                return new CategoryNotLowestLevelError(chosen.Id);
            }

            category = chosen;
        }
        else
        {
            category = DefaultPayslipCategory();
        }

        Result<Line, BudgetError> netPay = AddLine(
            new NewLine(
                category.Id,
                trimmed + NetPaySuffix,
                LineDirection.Income,
                LineType.Variable,
                [new Payer(ownerId, 100)],
                Beneficiary.ForMember(ownerId)),
            members,
            new HashSet<BeneficiaryTagId>());
        if (netPay.IsFailure)
        {
            return netPay.Error;
        }

        Payslip payslip = Payslip.Create(Id, ownerId, trimmed, netPay.Value.Id);
        _payslips.Add(payslip);
        AddDomainEvent(new PayslipAddedEvent(Id, payslip.Id, ownerId, payslip.Name));

        return payslip;
    }

    // A payslip's name is its owner's own within the budget, ignoring case; another owner may use it
    private bool IsPayslipNameTaken(UserId ownerId, string name, PayslipId? except) =>
        _payslips.Exists(p => p.OwnerId == ownerId
            && p.Id != except
            && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    // Where the other payslips' net pay sits, so a renamed or moved payslip category keeps the payslips together.
    // With none, the top-level "Payslips" category, made when there is none. When it has subcategories it is no
    // lowest-level category, so its own "Payslips" subcategory holds the net pay instead, made when there is none
    private Category DefaultPayslipCategory()
    {
        HashSet<LineId> netPays = [.. _payslips.Select(p => p.NetPayLineId)];
        Category? shared = _lines
            .Where(line => netPays.Contains(line.Id))
            .GroupBy(line => line.CategoryId)
            .Select(group => (Category: FindCategory(group.Key), Count: group.Count()))
            .Where(found => found.Category is not null)
            .OrderByDescending(found => found.Count)
            .ThenBy(found => found.Category!.Name, StringComparer.OrdinalIgnoreCase)
            .Select(found => found.Category)
            .FirstOrDefault();
        if (shared is not null)
        {
            return shared;
        }

        Category top = _categories.Find(c => c.IsTopLevel && string.Equals(c.Name, PayslipCategoryName, StringComparison.OrdinalIgnoreCase))
            ?? AddCategory(PayslipCategoryName, parentId: null).Value;
        if (!_categories.Exists(c => c.ParentId == top.Id))
        {
            return top;
        }

        return _categories.Find(c => c.ParentId == top.Id && string.Equals(c.Name, PayslipCategoryName, StringComparison.OrdinalIgnoreCase))
            ?? AddCategory(PayslipCategoryName, top.Id).Value;
    }

    /// <summary>
    /// Renames a payslip. Its owner stays, and its net pay line is renamed with it.
    /// </summary>
    /// <param name="payslipId">The payslip to rename.</param>
    /// <param name="name">The new name. Spaces around it are trimmed.</param>
    /// <returns>The payslip, or why it can't be renamed: it isn't in the budget, or the name is blank, too long or already one of its owner's other payslips.</returns>
    public Result<Payslip, BudgetError> RenamePayslip(PayslipId payslipId, string? name)
    {
        Payslip? payslip = _payslips.Find(p => p.Id == payslipId);
        if (payslip is null)
        {
            return new PayslipNotFoundError(payslipId);
        }

        if (!TextRule.TryTrim(name, Payslip.MaxNameLength, out string? trimmed))
        {
            return new InvalidPayslipNameError(name);
        }

        if (IsPayslipNameTaken(payslip.OwnerId, trimmed, except: payslip.Id))
        {
            return new PayslipNameTakenError(trimmed);
        }

        payslip.Rename(trimmed);
        _lines.Find(line => line.Id == payslip.NetPayLineId)?.Rename(trimmed + NetPaySuffix);
        AddDomainEvent(new PayslipRenamedEvent(Id, payslip.Id, payslip.Name));

        return payslip;
    }

    /// <summary>
    /// Removes a payslip, with its net pay. A payslip with any other line stays until those lines are gone. The net
    /// pay is removed as any line is (see <see cref="RemoveLine"/>): with payments, or with an amount planned in a month
    /// that is already frozen, it can't be, and nothing changes. Whether either is so lives outside the budget, so the
    /// caller says.
    /// </summary>
    /// <param name="payslipId">The payslip to remove.</param>
    /// <param name="hasPayments">Whether any payment was recorded against the net pay line.</param>
    /// <param name="hasFrozenPlannedAmount">Whether the net pay line has a non-zero planned amount in a frozen month.</param>
    /// <returns>Success, or why it can't be removed: it isn't in the budget, it has lines other than its net pay, or its
    /// net pay is in use.</returns>
    public UnitResult<BudgetError> RemovePayslip(PayslipId payslipId, bool hasPayments, bool hasFrozenPlannedAmount)
    {
        Payslip? payslip = _payslips.Find(p => p.Id == payslipId);
        if (payslip is null)
        {
            return UnitResult.Failure<BudgetError>(new PayslipNotFoundError(payslipId));
        }

        if (_lines.Exists(line => line.PayslipId == payslipId))
        {
            return UnitResult.Failure<BudgetError>(new PayslipHasLinesError(payslipId));
        }

        // Lines outside the payslip that follow its gross would be left with nothing to follow
        if (FollowersProblem(null, payslip) is { } followers)
        {
            return followers;
        }

        // The member picked a payslip, not its net pay line, so the reason names both
        if (hasPayments)
        {
            return new LineInUseError(
                payslip.NetPayLineId, $"{payslip.Name}{NetPaySuffix} has payments, so the payslip can't be removed.");
        }

        if (hasFrozenPlannedAmount)
        {
            return new LineInUseError(
                payslip.NetPayLineId,
                $"{payslip.Name}{NetPaySuffix} has an amount planned in a month that is already frozen, so the payslip can't be removed.");
        }

        UnitResult<BudgetError> netPayRemoved = RemoveLine(payslip.NetPayLineId, hasPayments, hasFrozenPlannedAmount);
        if (netPayRemoved.IsFailure)
        {
            return netPayRemoved;
        }

        _payslips.Remove(payslip);

        // A percentage a proposal staged to follow its gross has nothing left to follow
        _proposals.ForEach(proposal => proposal.TakeOutPayslip(payslip.Id));
        AddDomainEvent(new PayslipRemovedEvent(Id, payslip.Id, payslip.OwnerId, payslip.Name));

        return UnitResult.Success<BudgetError>();
    }
}
