using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// The budget's lines: what the household earns and spends on, each in a lowest-level category.
/// </summary>
public sealed partial class Budget
{
    private readonly List<Line> _lines = [];

    /// <summary>
    /// Gets the budget's lines, in every category.
    /// </summary>
    public IReadOnlyCollection<Line> Lines => _lines.AsReadOnly();

    /// <summary>
    /// Adds a line to a lowest-level category of the budget. Its payers are members who have signed in, with whole
    /// percentage shares that add to 100, and its beneficiary is a member who has signed in, the household, or an
    /// existing beneficiary tag. Whether they exist is stored elsewhere than the budget, so the caller says which of
    /// them do.
    /// </summary>
    /// <param name="line">What to add.</param>
    /// <param name="members">The members, among those the line names, who have signed in.</param>
    /// <param name="beneficiaryTags">The beneficiary tags, among those the line names, that exist.</param>
    /// <param name="rentalUnits">The rental units, among those the line names, that exist.</param>
    /// <returns>The new line, or why it can't be added: its name is blank or too long, its direction or line type is
    /// missing, its payers are wrong, its payslip or payslip kind is wrong, its category isn't in the budget or has
    /// subcategories, or a payer, a member beneficiary or a tag doesn't exist, or it is tied to a rental unit that
    /// doesn't exist or isn't an income line.</returns>
    public Result<Line, BudgetError> AddLine(
        NewLine line,
        IReadOnlySet<UserId> members,
        IReadOnlySet<BeneficiaryTagId> beneficiaryTags,
        IReadOnlySet<RentalUnitId>? rentalUnits = null)
    {
        Result<CheckedNewLine, BudgetError> checkedLine = CheckNewLine(line, members, beneficiaryTags, rentalUnits);
        if (checkedLine.IsFailure)
        {
            return checkedLine.Error;
        }

        CheckedNewLine ok = checkedLine.Value;

        // A payslip line takes no payments: its plan stands in as its actual
        Line added = Line.Create(
            Id, ok.Category.Id, ok.Name, ok.Direction, ok.LineType, ok.Payers, ok.Beneficiary, line.CanBeCut, line.RentalUnitId,
            takesPayments: line.TakesPayments && ok.Payslip is null, line.PayslipId, line.PayslipKind, line.IsTaxed);
        _lines.Add(added);
        AddDomainEvent(new LineAddedEvent(Id, added.Id, ok.Category.Id, added.Name));

        return added;
    }

    // Checks a new line against the budget's rules, whether it is added now or staged into a proposal
    private Result<CheckedNewLine, BudgetError> CheckNewLine(
        NewLine line,
        IReadOnlySet<UserId> members,
        IReadOnlySet<BeneficiaryTagId> beneficiaryTags,
        IReadOnlySet<RentalUnitId>? rentalUnits)
    {
        if (!TextRule.TryTrim(line.Name, Line.MaxNameLength, out string? name))
        {
            return new InvalidLineNameError(line.Name);
        }

        if (line.Direction is not { } direction || !Enum.IsDefined(direction))
        {
            return new InvalidLineDirectionError();
        }

        if (line.LineType is not { } lineType || !Enum.IsDefined(lineType))
        {
            return new InvalidLineTypeError();
        }

        Result<Payslip?, BudgetError> checkedPayslip = CheckPayslip(line.PayslipId, line.PayslipKind);
        if (checkedPayslip.IsFailure)
        {
            return checkedPayslip.Error;
        }

        Payslip? payslip = checkedPayslip.Value;

        // A payslip line is for, and paid by, the payslip's owner unless told otherwise. The payslip's owner signed in
        // when the payslip was added, so a default needs no look-up
        IReadOnlyList<Payer> payers = payslip is not null && line.Payers.Count == 0
            ? [new Payer(payslip.OwnerId, 100)]
            : line.Payers;
        Beneficiary? beneficiary = line.Beneficiary ?? (payslip is null ? null : Beneficiary.ForMember(payslip.OwnerId));
        if (beneficiary is null)
        {
            return new InvalidBeneficiaryError();
        }

        if (payslip is not null)
        {
            members = new HashSet<UserId>(members) { payslip.OwnerId };
        }

        if (PayersProblem(payers) is { } problem)
        {
            return new InvalidPayersError(problem);
        }

        Category? category = FindCategory(line.CategoryId);
        if (category is null)
        {
            return new CategoryNotFoundError(line.CategoryId);
        }

        if (!IsLowestLevel(category.Id))
        {
            return new CategoryNotLowestLevelError(category.Id);
        }

        if (ExistenceProblem(payers, beneficiary, members, beneficiaryTags) is { } missing)
        {
            return missing;
        }

        if (line.RentalUnitId is { } unit)
        {
            if (direction != LineDirection.Income)
            {
                return new UtilityRecoveryNotIncomeError(unit);
            }

            if (rentalUnits is null || !rentalUnits.Contains(unit))
            {
                return new RentalUnitNotFoundError(unit);
            }
        }

        return new CheckedNewLine(name, direction, lineType, payers, beneficiary, category, payslip);
    }

    private sealed record CheckedNewLine(
        string Name,
        LineDirection Direction,
        LineType LineType,
        IReadOnlyList<Payer> Payers,
        Beneficiary Beneficiary,
        Category Category,
        Payslip? Payslip);

    /// <summary>
    /// Changes a line: its name, type, payers, beneficiary and can-be-cut flag, the category it sits in, and the
    /// payslip it is part of, with its kind. A line put in a payslip takes no payments. What is left out stays as it is. A moved line keeps its identity, so what is planned for it moves with it.
    /// </summary>
    /// <param name="lineId">The line to change.</param>
    /// <param name="changes">What to change.</param>
    /// <param name="members">The members, among those the changes name, who have signed in.</param>
    /// <param name="beneficiaryTags">The beneficiary tags, among those the changes name, that exist.</param>
    /// <param name="hasPayments">Whether any payment was recorded against the line. Payments live outside the budget,
    /// so the caller says; it matters when the changes put the line in a payslip.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>. A change of the
    /// percentage, or of what the line is on its payslip, recalculates the line and what follows it from it.</param>
    /// <returns>The changed line, or why it can't be changed. A line with payments, or one tied to a rental unit, can't
    /// be put in a payslip. Nothing changes when it can't.</returns>
    public Result<Line, BudgetError> EditLine(
        LineId lineId,
        LineChanges changes,
        IReadOnlySet<UserId> members,
        IReadOnlySet<BeneficiaryTagId> beneficiaryTags,
        bool hasPayments = false,
        DateOnly? currentMonth = null)
    {
        Line? line = _lines.Find(l => l.Id == lineId);
        if (line is null)
        {
            return new LineNotFoundError(lineId);
        }

        if (changes.Percentage is not null && currentMonth is null)
        {
            throw new ArgumentException("Changing a percentage needs the current month.", nameof(currentMonth));
        }

        string? name = null;
        if (changes.Name is not null && !TextRule.TryTrim(changes.Name, Line.MaxNameLength, out name))
        {
            return new InvalidLineNameError(changes.Name);
        }

        if (changes.LineType is { } lineType && !Enum.IsDefined(lineType))
        {
            return new InvalidLineTypeError();
        }

        if (changes.Payers is not null && PayersProblem(changes.Payers) is { } problem)
        {
            return new InvalidPayersError(problem);
        }

        Result<Payslip?, BudgetError> payslip = CheckPayslip(changes.PayslipId, changes.PayslipKind);
        if (payslip.IsFailure)
        {
            return payslip.Error;
        }

        if (IsWorkedOutByHomeLoan(lineId) && (payslip.Value is not null || changes.LineType == LineType.Event))
        {
            return new LineIsWorkedOutByHomeLoanError(lineId);
        }

        // A payslip line stays in its payslip: a line outside one can join one, but none moves to another
        if (payslip.Value is not null && line.PayslipId is { } current && current != payslip.Value.Id)
        {
            return new PayslipLineCannotMoveError(lineId);
        }

        // A tax worked out from a known tax stays its payslip's tax
        if (FollowsKnownTax(lineId)
            && (changes.LineType is LineType.Event || (changes.PayslipKind is { } newKind && newKind != line.PayslipKind)))
        {
            return new LineFollowsKnownTaxError(lineId);
        }

        // The cash of a package stays an earning, and its funds company contributions
        if (FollowsPackage(lineId)
            && (changes.LineType is LineType.Event || (changes.PayslipKind is { } otherKind && otherKind != line.PayslipKind)))
        {
            return new LineFollowsPackageError(lineId);
        }

        // A percentage is checked as the line will be once these changes are made: an event line follows nothing, and a
        // payslip joined, a new kind on it or being taxed can close a chain of lines that follow each other
        if (changes.Percentage is not null || changes.PayslipId is not null || changes.LineType is not null || changes.IsTaxed is not null)
        {
            Percentage? percentage = changes.Percentage is { } edit ? edit.Value : line.Percentage;
            if (CheckPercentage(
                    line,
                    percentage,
                    changes.LineType ?? line.LineType,
                    changes.PayslipId ?? line.PayslipId,
                    changes.PayslipKind ?? line.PayslipKind,
                    changes.IsTaxed) is { } percentageProblem)
            {
                return percentageProblem;
            }
        }

        // The net pay is made with its payslip and isn't one of the payslip's lines
        if (payslip.Value is not null && _payslips.Exists(p => p.NetPayLineId == lineId))
        {
            return new InvalidPayslipLineError();
        }

        // A line takes payments or is a payslip line, never both, and a payslip line is pay, not utility recovery
        if (payslip.Value is not null)
        {
            if (hasPayments)
            {
                return new PayslipLineHasPaymentsError(lineId);
            }

            if (line.RentalUnitId is not null)
            {
                return new PayslipLineHasRentalUnitError(lineId);
            }
        }

        if (changes.CategoryId is { } categoryId)
        {
            Category? category = FindCategory(categoryId);
            if (category is null)
            {
                return new CategoryNotFoundError(categoryId);
            }

            if (!IsLowestLevel(category.Id))
            {
                return new CategoryNotLowestLevelError(category.Id);
            }
        }

        if (ExistenceProblem(changes.Payers ?? [], changes.Beneficiary, members, beneficiaryTags) is { } missing)
        {
            return missing;
        }

        (PayslipKind?, bool) before = (line.PayslipKind, line.IsTaxed);
        IReadOnlyList<LineId> followedBefore = Graph().FollowersInOrder([line.Id], includeRoots: true);
        bool moved = changes.CategoryId is { } target && target != line.CategoryId;
        line.Apply(
            name, changes.CategoryId, changes.LineType, changes.Payers, changes.Beneficiary, changes.CanBeCut,
            changes.PayslipId, changes.PayslipKind, changes.IsTaxed);
        AddDomainEvent(new LineEditedEvent(Id, line.Id, line.CategoryId, line.Name, moved));

        if (changes.Percentage is { } change && change.Value != line.Percentage)
        {
            ApplyPercentage(line, change.Value, currentMonth!.Value);
        }
        else if (currentMonth is { } month && line.PayslipId is not null && before != (line.PayslipKind, line.IsTaxed))
        {
            foreach (LineId affected in Graph().FollowersInOrder(followedBefore, includeRoots: true))
            {
                ReplanOne(_lines.Single(l => l.Id == affected), month);
            }
        }

        return line;
    }

    /// <summary>
    /// Removes a line. A line with payments, or with an amount planned in a month that is already frozen, can't be
    /// removed: ending it, by a dated change to R0, is how its plan stops. Nothing this month doesn't count as a
    /// payment here: it goes with the line. Whether either is so lives outside the budget, so the caller says.
    /// </summary>
    /// <param name="lineId">The line to remove.</param>
    /// <param name="hasPayments">Whether any payment other than Nothing this month has a split on the line.</param>
    /// <param name="hasFrozenPlannedAmount">Whether the line has a non-zero planned amount in a frozen month.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>. Removing a payslip's
    /// line recalculates the payslip's tax and net pay from it.</param>
    /// <returns>Nothing when the line is removed, or why it can't be: it isn't in the budget, the home
    /// loan or a payslip's package uses it, or it is in use.</returns>
    public UnitResult<BudgetError> RemoveLine(LineId lineId, bool hasPayments, bool hasFrozenPlannedAmount, DateOnly? currentMonth = null)
    {
        Line? line = _lines.Find(l => l.Id == lineId);
        if (line is null)
        {
            return new LineNotFoundError(lineId);
        }

        if (HomeLoan?.Uses(lineId) == true)
        {
            return new LineInUseError(lineId, $"The home loan uses {line.Name}, so it can't be removed. Remove the home loan first.");
        }

        if (FollowsPackage(lineId))
        {
            return new LineInUseError(lineId, $"The payslip's package works out {line.Name}, so it can't be removed. Take it out of the package on the payslip's page first.");
        }

        if (FollowersProblem(line, null) is { } followers)
        {
            return followers;
        }

        if (hasPayments)
        {
            return new LineInUseError(lineId, "The line has payments, so it can't be removed.");
        }

        if (hasFrozenPlannedAmount)
        {
            return new LineInUseError(
                lineId, "The line has an amount planned in a month that is already frozen, so it can't be removed.");
        }

        IReadOnlyList<LineId> followed = Graph().FollowersInOrder([line.Id], includeRoots: false);
        _lines.Remove(line);
        _payslips.Find(p => p.KnownTaxLineId == line.Id)?.ForgetKnownTaxes();

        // What proposals staged to the line has nothing left to change
        _proposals.ForEach(proposal => proposal.TakeOutLine(line.Id));
        if (currentMonth is { } month)
        {
            foreach (LineId follower in followed)
            {
                ReplanOne(_lines.Single(l => l.Id == follower), month);
            }
        }

        ForgetSuggestionsAbout(line.Id);
        AddDomainEvent(new LineRemovedEvent(Id, line.Id, line.CategoryId, line.Name));

        return UnitResult.Success<BudgetError>();
    }

    // The payslip a line is put in, with its kind: both or neither. No payslip is no problem, and gives none
    private Result<Payslip?, BudgetError> CheckPayslip(PayslipId? payslipId, PayslipKind? kind)
    {
        if (payslipId is not { } id)
        {
            return kind is null ? Result.Success<Payslip?, BudgetError>(null) : new InvalidPayslipLineError();
        }

        Payslip? payslip = _payslips.Find(p => p.Id == id);
        if (payslip is null)
        {
            return new PayslipNotFoundError(id);
        }

        return kind is { } given && Enum.IsDefined(given)
            ? Result.Success<Payslip?, BudgetError>(payslip)
            : new InvalidPayslipKindError();
    }

    // Whether the payers, and the member or tag a beneficiary names, exist
    private static BudgetError? ExistenceProblem(
        IReadOnlyList<Payer> payers,
        Beneficiary? beneficiary,
        IReadOnlySet<UserId> members,
        IReadOnlySet<BeneficiaryTagId> beneficiaryTags)
    {
        if (payers.FirstOrDefault(payer => !members.Contains(payer.UserId)) is { } stranger)
        {
            return new PayerNotAMemberError(stranger.UserId);
        }

        if (beneficiary?.MemberId is { } member && !members.Contains(member))
        {
            return new BeneficiaryNotAMemberError(member);
        }

        if (beneficiary?.TagId is { } tag && !beneficiaryTags.Contains(tag))
        {
            return new BeneficiaryTagNotFoundError(tag);
        }

        return null;
    }

    internal static string? PayersProblem(IReadOnlyList<Payer> payers)
    {
        if (payers.Count == 0)
        {
            return "A line needs at least one payer.";
        }

        if (payers.Select(payer => payer.UserId).Distinct().Count() != payers.Count)
        {
            return "A member can be a payer only once.";
        }

        if (payers.Any(payer => payer.Percent is < 1 or > 100))
        {
            return "A payer's share is a whole percentage from 1 to 100.";
        }

        return payers.Sum(payer => payer.Percent) == 100 ? null : "The payers' shares must add up to 100.";
    }
}
