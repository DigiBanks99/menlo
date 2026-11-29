using CSharpFunctionalExtensions;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.Events;
using Menlo.Lib.Budget.ValueObjects;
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
    /// missing, its payers are wrong, its category isn't in the budget or has subcategories, or a payer, a member
    /// beneficiary or a tag doesn't exist, or it is tied to a rental unit that
    /// doesn't exist or isn't an income line.</returns>
    public Result<Line, BudgetError> AddLine(
        NewLine line,
        IReadOnlySet<UserId> members,
        IReadOnlySet<BeneficiaryTagId> beneficiaryTags,
        IReadOnlySet<RentalUnitId>? rentalUnits = null)
    {
        string? name = line.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > Line.MaxNameLength)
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

        if (PayersProblem(line.Payers) is { } problem)
        {
            return new InvalidPayersError(problem);
        }

        Category? category = _categories.Find(c => c.Id == line.CategoryId);
        if (category is null)
        {
            return new CategoryNotFoundError(line.CategoryId);
        }

        if (_categories.Exists(c => c.ParentId == category.Id))
        {
            return new CategoryNotLowestLevelError(category.Id);
        }

        if (line.Payers.FirstOrDefault(payer => !members.Contains(payer.UserId)) is { } stranger)
        {
            return new PayerNotAMemberError(stranger.UserId);
        }

        Beneficiary beneficiary = line.Beneficiary;
        if (beneficiary.MemberId is { } member && !members.Contains(member))
        {
            return new BeneficiaryNotAMemberError(member);
        }

        if (beneficiary.TagId is { } tag && !beneficiaryTags.Contains(tag))
        {
            return new BeneficiaryTagNotFoundError(tag);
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

        Line added = Line.Create(
            Id, category.Id, name, direction, lineType, line.Payers, beneficiary, line.CanBeCut, line.RentalUnitId);
        _lines.Add(added);
        AddDomainEvent(new LineAddedEvent(Id, added.Id, category.Id, added.Name));

        return added;
    }

    private static string? PayersProblem(IReadOnlyList<Payer> payers)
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
