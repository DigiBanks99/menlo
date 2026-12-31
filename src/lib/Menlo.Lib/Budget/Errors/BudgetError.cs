using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Errors;

/// <summary>
/// Base class for budget domain errors.
/// </summary>
/// <param name="code">Machine-readable error code.</param>
/// <param name="message">Human-readable error message.</param>
public class BudgetError(string code, string message) : Error(code, message);

/// <summary>
/// Error indicating a year that can't be a budget's calendar year.
/// </summary>
/// <param name="year">The year given.</param>
public sealed class InvalidBudgetYearError(int year)
    : BudgetError("Budget.InvalidYear", $"{year} isn't a budget year.")
{
    /// <summary>
    /// Gets the year given.
    /// </summary>
    public int Year { get; } = year;
}

/// <summary>
/// Error indicating the year already has a budget. There is one budget per year.
/// </summary>
/// <param name="year">The year that already has a budget.</param>
public sealed class BudgetYearTakenError(int year)
    : BudgetError("Budget.YearTaken", $"{year} already has a budget.")
{
    /// <summary>
    /// Gets the year that already has a budget.
    /// </summary>
    public int Year { get; } = year;
}

/// <summary>
/// Error indicating a budget can't be deleted because one of its lines has a payment.
/// </summary>
/// <param name="year">The year of the budget.</param>
public sealed class BudgetHasPaymentsError(int year)
    : BudgetError("Budget.HasPayments", $"The {year} budget has payments, so it can't be deleted.")
{
    /// <summary>
    /// Gets the year of the budget.
    /// </summary>
    public int Year { get; } = year;
}

/// <summary>
/// Error indicating a budget can't be deleted because its year has started, so a month of it is frozen.
/// </summary>
/// <param name="year">The year of the budget.</param>
public sealed class BudgetYearStartedError(int year)
    : BudgetError("Budget.YearStarted", $"{year} has started, so its months are frozen and the budget can't be deleted.")
{
    /// <summary>
    /// Gets the year of the budget.
    /// </summary>
    public int Year { get; } = year;
}

/// <summary>
/// Error indicating the budget was changed by someone else while this change was being made, so this change was not
/// saved. Reloading shows what they changed.
/// </summary>
public sealed class BudgetChangedError()
    : BudgetError("Budget.Changed", Text)
{
    /// <summary>
    /// The words that tell the person what happened.
    /// </summary>
    public const string Text = "Someone else changed the budget. Reload to see their change.";
}

/// <summary>
/// Error indicating a name that can't be a category's: it is blank, or longer than
/// <see cref="Category.MaxNameLength"/> characters.
/// </summary>
/// <param name="name">The name given.</param>
public sealed class InvalidCategoryNameError(string? name)
    : BudgetError("Budget.InvalidCategoryName", $"A category needs a name, of at most {Category.MaxNameLength} characters.")
{
    /// <summary>
    /// Gets the name given.
    /// </summary>
    public string? Name { get; } = name;
}

/// <summary>
/// Error indicating a category with the same name, ignoring case, already sits at the same place in the budget: at the
/// top level, or under the same parent.
/// </summary>
/// <param name="name">The name that is taken.</param>
public sealed class CategoryNameTakenError(string name)
    : BudgetError("Budget.CategoryNameTaken", $"There is already a category called \"{name}\" here.")
{
    /// <summary>
    /// Gets the name that is taken.
    /// </summary>
    public string Name { get; } = name;
}

/// <summary>
/// Error indicating a category would sit a third level deep, because its parent is itself a subcategory. Categories
/// nest at most two deep.
/// </summary>
/// <param name="parentId">The subcategory it was to sit under.</param>
public sealed class CategoryTooDeepError(CategoryId parentId)
    : BudgetError("Budget.CategoryTooDeep", "Categories nest at most two deep, so a subcategory can't have subcategories.")
{
    /// <summary>
    /// Gets the subcategory it was to sit under.
    /// </summary>
    public CategoryId ParentId { get; } = parentId;
}

/// <summary>
/// Error indicating a category was to be moved under itself.
/// </summary>
/// <param name="categoryId">The category.</param>
public sealed class CategoryOwnParentError(CategoryId categoryId)
    : BudgetError("Budget.CategoryOwnParent", "A category can't be moved under itself.")
{
    /// <summary>
    /// Gets the category.
    /// </summary>
    public CategoryId CategoryId { get; } = categoryId;
}

/// <summary>
/// Error indicating a category with subcategories was to be moved under another category. That would put its
/// subcategories a third level deep.
/// </summary>
/// <param name="categoryId">The category with subcategories.</param>
public sealed class CategoryHasChildrenError(CategoryId categoryId)
    : BudgetError("Budget.CategoryHasChildren", "A category with subcategories can't be moved under another category.")
{
    /// <summary>
    /// Gets the category with subcategories.
    /// </summary>
    public CategoryId CategoryId { get; } = categoryId;
}

/// <summary>
/// Error indicating a category was to go under a parent that has lines. Lines sit in the lowest level, so a category
/// with lines can't gain subcategories.
/// </summary>
/// <param name="categoryId">The parent that has lines.</param>
public sealed class CategoryHasLinesError(CategoryId categoryId)
    : BudgetError("Budget.CategoryHasLines", "A category with lines can't have subcategories.")
{
    /// <summary>
    /// Gets the parent that has lines.
    /// </summary>
    public CategoryId CategoryId { get; } = categoryId;
}

/// <summary>
/// Error indicating the budget has no category with the ID given.
/// </summary>
/// <param name="categoryId">The ID given.</param>
public sealed class CategoryNotFoundError(CategoryId categoryId)
    : BudgetError("Budget.CategoryNotFound", "The budget has no such category.")
{
    /// <summary>
    /// Gets the ID given.
    /// </summary>
    public CategoryId CategoryId { get; } = categoryId;
}

/// <summary>
/// Error indicating a category can't be removed because it isn't empty: it still has subcategories or lines.
/// </summary>
/// <param name="categoryId">The category that isn't empty.</param>
public sealed class CategoryNotEmptyError(CategoryId categoryId)
    : BudgetError("Budget.CategoryNotEmpty", "The category isn't empty, so it can't be removed. Remove what is in it first.")
{
    /// <summary>
    /// Gets the category that isn't empty.
    /// </summary>
    public CategoryId CategoryId { get; } = categoryId;
}

/// <summary>
/// Error indicating a category can't be removed because payments have unsorted splits on it. Sorting them onto lines
/// is how they leave the category.
/// </summary>
/// <param name="categoryId">The category that holds unsorted splits.</param>
public sealed class CategoryHasUnsortedSplitsError(CategoryId categoryId)
    : BudgetError("Budget.CategoryHasUnsortedSplits", "The category has unsorted splits, so it can't be removed. Sort them onto lines first.")
{
    /// <summary>
    /// Gets the category that holds unsorted splits.
    /// </summary>
    public CategoryId CategoryId { get; } = categoryId;
}

/// <summary>
/// Error indicating the year has no budget.
/// </summary>
/// <param name="year">The year given.</param>
public sealed class BudgetNotFoundError(int year)
    : BudgetError("Budget.NotFound", $"{year} has no budget.")
{
    /// <summary>
    /// Gets the year given.
    /// </summary>
    public int Year { get; } = year;
}

/// <summary>
/// Error indicating a name that can't be a budget line's: it is blank, or longer than
/// <see cref="Line.MaxNameLength"/> characters.
/// </summary>
/// <param name="name">The name given.</param>
public sealed class InvalidLineNameError(string? name)
    : BudgetError("Budget.InvalidLineName", $"A line needs a name, of at most {Line.MaxNameLength} characters.")
{
    /// <summary>
    /// Gets the name given.
    /// </summary>
    public string? Name { get; } = name;
}

/// <summary>
/// Error indicating a line has no direction, or one that is neither income nor expense.
/// </summary>
public sealed class InvalidLineDirectionError()
    : BudgetError("Budget.InvalidLineDirection", "A line is either income or an expense.");

/// <summary>
/// Error indicating a line has no line type, or one that is not fixed, variable, provision or event.
/// </summary>
public sealed class InvalidLineTypeError()
    : BudgetError("Budget.InvalidLineType", "A line is fixed, variable, a provision or an event.");

/// <summary>
/// Error indicating a line's payers can't pay for it: there are none, one is repeated or has a share outside 1 to
/// 100, or the shares don't add to 100.
/// </summary>
/// <param name="reason">What is wrong with the payers.</param>
public sealed class InvalidPayersError(string reason)
    : BudgetError("Budget.InvalidPayers", reason);

/// <summary>
/// Error indicating a line's beneficiary isn't exactly one of a member, a beneficiary tag or the household.
/// </summary>
public sealed class InvalidBeneficiaryError()
    : BudgetError("Budget.InvalidBeneficiary", "A line is for exactly one of a member, a beneficiary tag or the household.");

/// <summary>
/// Error indicating a line was to sit in a category that has subcategories. Lines sit in the lowest level.
/// </summary>
/// <param name="categoryId">The category given.</param>
public sealed class CategoryNotLowestLevelError(CategoryId categoryId)
    : BudgetError("Budget.CategoryNotLowestLevel", "A line sits in a category without subcategories.")
{
    /// <summary>
    /// Gets the category given.
    /// </summary>
    public CategoryId CategoryId { get; } = categoryId;
}

/// <summary>
/// Error indicating a payer who hasn't signed in, so isn't a household member.
/// </summary>
/// <param name="userId">The payer given.</param>
public sealed class PayerNotAMemberError(UserId userId)
    : BudgetError("Budget.PayerNotAMember", "A payer must be a member who has signed in.")
{
    /// <summary>
    /// Gets the payer given.
    /// </summary>
    public UserId UserId { get; } = userId;
}

/// <summary>
/// Error indicating a beneficiary who hasn't signed in, so isn't a household member.
/// </summary>
/// <param name="userId">The member given.</param>
public sealed class BeneficiaryNotAMemberError(UserId userId)
    : BudgetError("Budget.BeneficiaryNotAMember", "A member beneficiary must be a member who has signed in.")
{
    /// <summary>
    /// Gets the member given.
    /// </summary>
    public UserId UserId { get; } = userId;
}

/// <summary>
/// Error indicating there is no beneficiary tag with the ID given.
/// </summary>
/// <param name="tagId">The ID given.</param>
public sealed class BeneficiaryTagNotFoundError(BeneficiaryTagId tagId)
    : BudgetError("Budget.BeneficiaryTagNotFound", "There is no such beneficiary tag.")
{
    /// <summary>
    /// Gets the ID given.
    /// </summary>
    public BeneficiaryTagId TagId { get; } = tagId;
}

/// <summary>
/// Error indicating a name that can't be a beneficiary tag's: it is blank, or longer than
/// <see cref="BeneficiaryTag.MaxNameLength"/> characters.
/// </summary>
/// <param name="name">The name given.</param>
public sealed class InvalidBeneficiaryTagNameError(string? name)
    : BudgetError("Budget.InvalidBeneficiaryTagName", $"A beneficiary tag needs a name, of at most {BeneficiaryTag.MaxNameLength} characters.")
{
    /// <summary>
    /// Gets the name given.
    /// </summary>
    public string? Name { get; } = name;
}

/// <summary>
/// Error indicating another beneficiary tag already has the name, ignoring case.
/// </summary>
/// <param name="name">The name that is taken.</param>
public sealed class BeneficiaryTagNameTakenError(string name)
    : BudgetError("Budget.BeneficiaryTagNameTaken", $"There is already a beneficiary tag called \"{name}\".")
{
    /// <summary>
    /// Gets the name that is taken.
    /// </summary>
    public string Name { get; } = name;
}

/// <summary>
/// Error indicating a month that isn't a month of the year, from 1 to 12.
/// </summary>
/// <param name="month">The month given.</param>
public sealed class InvalidMonthError(int month)
    : BudgetError("Budget.InvalidMonth", "A month is a number from 1 to 12.")
{
    /// <summary>
    /// Gets the month given.
    /// </summary>
    public int Month { get; } = month;
}

/// <summary>
/// Error indicating a commit from a month before the current month. A frozen month never changes.
/// </summary>
/// <param name="month">The month given.</param>
public sealed class CommitMonthFrozenError(int month)
    : BudgetError("Budget.CommitMonthFrozen", "Amounts can only be committed from the current month or later.")
{
    /// <summary>
    /// Gets the month given.
    /// </summary>
    public int Month { get; } = month;
}

/// <summary>
/// Error indicating an override set or removed on a month before the current month. A frozen month never changes.
/// </summary>
/// <param name="month">The month given.</param>
public sealed class OverrideMonthFrozenError(int month)
    : BudgetError("Budget.OverrideMonthFrozen", "Overrides can only be set or removed from the current month onwards.")
{
    /// <summary>
    /// Gets the month given.
    /// </summary>
    public int Month { get; } = month;
}

/// <summary>
/// Error indicating an override whose amount is below zero.
/// </summary>
public sealed class InvalidOverrideError()
    : BudgetError("Budget.InvalidOverride", "An override's amount can't be below zero.");

/// <summary>
/// Error indicating a month of a line has no override to remove.
/// </summary>
/// <param name="lineId">The line.</param>
/// <param name="month">The month given.</param>
public sealed class OverrideNotFoundError(LineId lineId, int month)
    : BudgetError("Budget.OverrideNotFound", "The month has no override to remove.")
{
    /// <summary>
    /// Gets the line.
    /// </summary>
    public LineId LineId { get; } = lineId;

    /// <summary>
    /// Gets the month given.
    /// </summary>
    public int Month { get; } = month;
}

/// <summary>
/// Error indicating a seasonal variation whose months are all before the current month. A frozen month never changes,
/// so a variation with at least one open month applies to its open months only, and one with none has nothing to do.
/// </summary>
public sealed class SeasonalVariationMonthsFrozenError()
    : BudgetError("Budget.SeasonalVariationMonthsFrozen", "A seasonal variation needs at least one month that is the current month or a later one.");

/// <summary>
/// Error indicating a seasonal variation that has no months or a month twice, isn't exactly one of a percentage or an
/// amount, would take the line below zero, or is on a line that has no baseline to vary.
/// </summary>
/// <param name="reason">Why the variation is refused.</param>
public sealed class InvalidSeasonalVariationError(string reason)
    : BudgetError("Budget.InvalidSeasonalVariation", reason);

/// <summary>
/// Error indicating the line has no seasonal variation with the ID given.
/// </summary>
/// <param name="seasonalVariationId">The ID given.</param>
public sealed class SeasonalVariationNotFoundError(SeasonalVariationId seasonalVariationId)
    : BudgetError("Budget.SeasonalVariationNotFound", "The line has no such seasonal variation.")
{
    /// <summary>
    /// Gets the ID given.
    /// </summary>
    public SeasonalVariationId SeasonalVariationId { get; } = seasonalVariationId;
}

/// <summary>
/// Error indicating a yearly change from a month before the current month. A frozen month never changes.
/// </summary>
/// <param name="month">The month given.</param>
public sealed class YearlyChangeMonthFrozenError(int month)
    : BudgetError("Budget.YearlyChangeMonthFrozen", "A yearly change can only start in the current month or a later one.")
{
    /// <summary>
    /// Gets the month given.
    /// </summary>
    public int Month { get; } = month;
}

/// <summary>
/// Error indicating a yearly change that isn't exactly one of a percentage or an amount, or whose percentage would take
/// the line below zero.
/// </summary>
/// <param name="reason">Why the change is refused.</param>
public sealed class InvalidYearlyChangeError(string reason)
    : BudgetError("Budget.InvalidYearlyChange", reason);

/// <summary>
/// Error indicating the line has no yearly change with the ID given.
/// </summary>
/// <param name="yearlyChangeId">The ID given.</param>
public sealed class YearlyChangeNotFoundError(YearlyChangeId yearlyChangeId)
    : BudgetError("Budget.YearlyChangeNotFound", "The line has no such yearly change.")
{
    /// <summary>
    /// Gets the ID given.
    /// </summary>
    public YearlyChangeId YearlyChangeId { get; } = yearlyChangeId;
}

/// <summary>
/// Error indicating an event amount set or removed on a month before the current month. A frozen month never changes.
/// </summary>
/// <param name="month">The month given.</param>
public sealed class EventAmountMonthFrozenError(int month)
    : BudgetError("Budget.EventAmountMonthFrozen", "Event amounts can only be set or removed from the current month onwards.")
{
    /// <summary>
    /// Gets the month given.
    /// </summary>
    public int Month { get; } = month;
}

/// <summary>
/// Error indicating an event amount below zero.
/// </summary>
public sealed class InvalidEventAmountError()
    : BudgetError("Budget.InvalidEventAmount", "An event amount can't be below zero.");

/// <summary>
/// Error indicating an event amount set or removed on a line that isn't an event line. Only event lines have amounts
/// in chosen months.
/// </summary>
/// <param name="lineId">The line given.</param>
public sealed class NotAnEventLineError(LineId lineId)
    : BudgetError("Budget.NotAnEventLine", "Only an event line has amounts in chosen months.")
{
    /// <summary>
    /// Gets the line given.
    /// </summary>
    public LineId LineId { get; } = lineId;
}

/// <summary>
/// Error indicating a month of an event line has no amount to remove.
/// </summary>
/// <param name="lineId">The line.</param>
/// <param name="month">The month given.</param>
public sealed class EventAmountNotFoundError(LineId lineId, int month)
    : BudgetError("Budget.EventAmountNotFound", "The month has no event amount to remove.")
{
    /// <summary>
    /// Gets the line.
    /// </summary>
    public LineId LineId { get; } = lineId;

    /// <summary>
    /// Gets the month given.
    /// </summary>
    public int Month { get; } = month;
}

/// <summary>
/// Error indicating the budget has no line with the ID given.
/// </summary>
/// <param name="lineId">The ID given.</param>
public sealed class LineNotFoundError(LineId lineId)
    : BudgetError("Budget.LineNotFound", "The budget has no such line.")
{
    /// <summary>
    /// Gets the ID given.
    /// </summary>
    public LineId LineId { get; } = lineId;
}

/// <summary>
/// Error indicating a line can't be removed because it has payments, or an amount planned in a month that is already
/// frozen. Ending a line is a dated change to R0 instead.
/// </summary>
/// <param name="lineId">The line that was to be removed.</param>
/// <param name="reason">Why the line is in use.</param>
public sealed class LineInUseError(LineId lineId, string reason)
    : BudgetError("Budget.LineInUse", reason)
{
    /// <summary>
    /// Gets the line that was to be removed.
    /// </summary>
    public LineId LineId { get; } = lineId;
}

/// <summary>
/// Error indicating a commit whose amounts can't be committed: an amount is below zero, or a line is in it twice.
/// </summary>
/// <param name="reason">What is wrong with the amounts.</param>
public sealed class InvalidCommitError(string reason)
    : BudgetError("Budget.InvalidCommit", reason);

/// <summary>
/// Error indicating a name that can't be a payslip's: it is blank, or longer than
/// <see cref="Payslip.MaxNameLength"/> characters.
/// </summary>
/// <param name="name">The name given.</param>
public sealed class InvalidPayslipNameError(string? name)
    : BudgetError("Budget.InvalidPayslipName", $"A payslip needs a name, of at most {Payslip.MaxNameLength} characters.")
{
    /// <summary>
    /// Gets the name given.
    /// </summary>
    public string? Name { get; } = name;
}

/// <summary>
/// Error indicating a payslip name that another payslip of the same owner in the budget already has, ignoring case.
/// </summary>
/// <param name="name">The name given.</param>
public sealed class PayslipNameTakenError(string name)
    : BudgetError("Budget.PayslipNameTaken", $"The owner already has a payslip called \"{name}\".")
{
    /// <summary>
    /// Gets the name given.
    /// </summary>
    public string Name { get; } = name;
}

/// <summary>
/// Error indicating the budget has no payslip with the ID given.
/// </summary>
/// <param name="payslipId">The ID given.</param>
public sealed class PayslipNotFoundError(PayslipId payslipId)
    : BudgetError("Budget.PayslipNotFound", "The budget has no such payslip.")
{
    /// <summary>
    /// Gets the ID given.
    /// </summary>
    public PayslipId PayslipId { get; } = payslipId;
}

/// <summary>
/// Error indicating a member whose view was asked for who hasn't signed in, so isn't a household member.
/// </summary>
/// <param name="userId">The member given.</param>
public sealed class MemberNotFoundError(UserId userId)
    : BudgetError("Budget.MemberNotFound", "There is no such member.")
{
    /// <summary>
    /// Gets the member given.
    /// </summary>
    public UserId UserId { get; } = userId;
}

/// <summary>
/// Error indicating a payslip's owner who hasn't signed in, so isn't a household member.
/// </summary>
/// <param name="userId">The owner given.</param>
public sealed class PayslipOwnerNotAMemberError(UserId userId)
    : BudgetError("Budget.PayslipOwnerNotAMember", "A payslip belongs to a member who has signed in.")
{
    /// <summary>
    /// Gets the owner given.
    /// </summary>
    public UserId UserId { get; } = userId;
}

/// <summary>
/// Error indicating a payslip line has no payslip kind, or one that is not a known kind.
/// </summary>
public sealed class InvalidPayslipKindError()
    : BudgetError(
        "Budget.InvalidPayslipKind",
        "A payslip line is an earning, a company contribution, a deduction before tax, tax or a deduction after tax.");

/// <summary>
/// Error indicating a line was given a payslip without a kind, or a kind without a payslip. A line is in a payslip
/// with a kind, or in neither.
/// </summary>
public sealed class InvalidPayslipLineError()
    : BudgetError("Budget.InvalidPayslipLine", "A line is in a payslip with a payslip kind, or in neither.");

/// <summary>
/// Error indicating a line with payments was to be put in a payslip. A line takes payments or is a payslip line, never
/// both.
/// </summary>
/// <param name="lineId">The line given.</param>
public sealed class PayslipLineHasPaymentsError(LineId lineId)
    : BudgetError("Budget.PayslipLineHasPayments", "A line with payments can't be put in a payslip.")
{
    /// <summary>
    /// Gets the line given.
    /// </summary>
    public LineId LineId { get; } = lineId;
}

/// <summary>
/// Error indicating a line tied to a rental unit was to be put in a payslip. A payslip line is pay, not utility
/// recovery.
/// </summary>
/// <param name="lineId">The line given.</param>
public sealed class PayslipLineHasRentalUnitError(LineId lineId)
    : BudgetError("Budget.PayslipLineHasRentalUnit", "A line tied to a rental unit can't be put in a payslip.")
{
    /// <summary>
    /// Gets the line given.
    /// </summary>
    public LineId LineId { get; } = lineId;
}

/// <summary>
/// Error indicating a payslip line was to be put in another payslip. A payslip line stays in its payslip: to put it in
/// another, remove it and add it again.
/// </summary>
/// <param name="lineId">The line given.</param>
public sealed class PayslipLineCannotMoveError(LineId lineId)
    : BudgetError(
        "Budget.PayslipLineCannotMove",
        "A payslip line can't move to another payslip. Remove the line and add it again in the right payslip.")
{
    /// <summary>
    /// Gets the line given.
    /// </summary>
    public LineId LineId { get; } = lineId;
}

/// <summary>
/// Error indicating a payslip can't be removed because it still has lines other than its net pay.
/// </summary>
/// <param name="payslipId">The payslip given.</param>
public sealed class PayslipHasLinesError(PayslipId payslipId)
    : BudgetError("Budget.PayslipHasLines", "A payslip with lines other than its net pay can't be removed.")
{
    /// <summary>
    /// Gets the payslip given.
    /// </summary>
    public PayslipId PayslipId { get; } = payslipId;
}

/// <summary>
/// Error indicating a name that can't be a trigger's: it is blank, or longer than
/// <see cref="Trigger.MaxNameLength"/> characters.
/// </summary>
/// <param name="name">The name given.</param>
public sealed class InvalidTriggerNameError(string? name)
    : BudgetError("Budget.InvalidTriggerName", $"A trigger needs a name, of at most {Trigger.MaxNameLength} characters.")
{
    /// <summary>
    /// Gets the name given.
    /// </summary>
    public string? Name { get; } = name;
}

/// <summary>
/// Error indicating a trigger set or moved to a month before the current month. A frozen month never changes.
/// </summary>
/// <param name="month">The month given.</param>
public sealed class TriggerMonthFrozenError(int month)
    : BudgetError("Budget.TriggerMonthFrozen", "A trigger can only be expected in the current month or a later one.")
{
    /// <summary>
    /// Gets the month given.
    /// </summary>
    public int Month { get; } = month;
}

/// <summary>
/// Error indicating a trigger can't be put back to expected because its budget's year has no open month.
/// </summary>
/// <param name="year">The budget's year.</param>
public sealed class TriggerYearClosedError(int year)
    : BudgetError("Budget.TriggerYearClosed", "That year is closed, so its triggers stay as they are.")
{
    /// <summary>
    /// Gets the budget's year.
    /// </summary>
    public int Year { get; } = year;
}

/// <summary>
/// Error indicating the budget has no folded trigger with the ID given: year copy didn't fold that trigger into it, or
/// it has been put back since.
/// </summary>
/// <param name="foldedTriggerId">The ID given.</param>
public sealed class TriggerNotFoldedError(FoldedTriggerId foldedTriggerId)
    : BudgetError("Budget.FoldedTriggerNotFound", "The budget has no such trigger carried as happened.")
{
    /// <summary>
    /// Gets the ID given.
    /// </summary>
    public FoldedTriggerId FoldedTriggerId { get; } = foldedTriggerId;
}

/// <summary>
/// Error indicating the budget has no trigger with the ID given.
/// </summary>
/// <param name="triggerId">The ID given.</param>
public sealed class TriggerNotFoundError(TriggerId triggerId)
    : BudgetError("Budget.TriggerNotFound", "The budget has no such trigger.")
{
    /// <summary>
    /// Gets the ID given.
    /// </summary>
    public TriggerId TriggerId { get; } = triggerId;
}

/// <summary>
/// Error indicating a conditional change that isn't exactly one of a percentage or an amount, or whose percentage would
/// take the line below zero.
/// </summary>
/// <param name="reason">Why the change is refused.</param>
public sealed class InvalidConditionalChangeError(string reason)
    : BudgetError("Budget.InvalidConditionalChange", reason);

/// <summary>
/// Error indicating the line has no conditional change with the ID given.
/// </summary>
/// <param name="conditionalChangeId">The ID given.</param>
public sealed class ConditionalChangeNotFoundError(ConditionalChangeId conditionalChangeId)
    : BudgetError("Budget.ConditionalChangeNotFound", "The line has no such conditional change.")
{
    /// <summary>
    /// Gets the ID given.
    /// </summary>
    public ConditionalChangeId ConditionalChangeId { get; } = conditionalChangeId;
}

/// <summary>
/// Error indicating a trigger can't be removed because lines still have effects that follow it (conditional changes,
/// triggered who-pays changes or triggered rental shares) or proposals have changes that use it. They have to be removed
/// first.
/// </summary>
/// <param name="triggerId">The trigger given.</param>
/// <param name="triggerName">Its name.</param>
/// <param name="lineNames">The names of the lines with effects that follow it, each once.</param>
/// <param name="proposalNames">The names of the proposals with changes that use it, each once.</param>
public sealed class TriggerHasEffectsError(
    TriggerId triggerId,
    string triggerName,
    IReadOnlyList<string> lineNames,
    IReadOnlyList<string> proposalNames)
    : BudgetError("Budget.TriggerHasEffects", MessageFor(triggerName, lineNames, proposalNames))
{
    /// <summary>
    /// Gets the trigger given.
    /// </summary>
    public TriggerId TriggerId { get; } = triggerId;

    /// <summary>
    /// Gets the names of the lines with effects that follow the trigger, each once.
    /// </summary>
    public IReadOnlyList<string> LineNames { get; } = lineNames;

    /// <summary>
    /// Gets the names of the proposals with changes that use the trigger, each once.
    /// </summary>
    public IReadOnlyList<string> ProposalNames { get; } = proposalNames;

    private static string MessageFor(string trigger, IReadOnlyList<string> lines, IReadOnlyList<string> proposals)
    {
        string? follow = lines.Count == 0 ? null : $"changes on {Listed(lines)} follow it";
        string? use = proposals.Count switch
        {
            0 => null,
            1 => $"the proposal {proposals[0]} uses it",
            _ => $"the proposals {Listed(proposals)} use it"
        };

        return $"{trigger} can't be removed yet: {string.Join(", and ", new[] { follow, use }.OfType<string>())}. Remove those first.";
    }

    // "Rent", "Rent and Salary", "Rent, Salary and Water"
    private static string Listed(IReadOnlyList<string> names) =>
        names.Count == 1 ? names[0] : $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}";
}

/// <summary>
/// Error indicating a name that can't be a proposal's: it is blank, or longer than
/// <see cref="Proposal.MaxNameLength"/> characters.
/// </summary>
/// <param name="name">The name given.</param>
public sealed class InvalidProposalNameError(string? name)
    : BudgetError("Budget.InvalidProposalName", $"A proposal needs a name, of at most {Proposal.MaxNameLength} characters.")
{
    /// <summary>
    /// Gets the name given.
    /// </summary>
    public string? Name { get; } = name;
}

/// <summary>
/// Error indicating the budget has no proposal with the ID given.
/// </summary>
/// <param name="proposalId">The ID given.</param>
public sealed class ProposalNotFoundError(ProposalId proposalId)
    : BudgetError("Budget.ProposalNotFound", "The budget has no such proposal.")
{
    /// <summary>
    /// Gets the ID given.
    /// </summary>
    public ProposalId ProposalId { get; } = proposalId;
}

/// <summary>
/// Error indicating the proposal has no change with the ID given.
/// </summary>
/// <param name="proposalChangeId">The ID given.</param>
public sealed class ProposalChangeNotFoundError(ProposalChangeId proposalChangeId)
    : BudgetError("Budget.ProposalChangeNotFound", "The proposal has no such change.")
{
    /// <summary>
    /// Gets the ID given.
    /// </summary>
    public ProposalChangeId ProposalChangeId { get; } = proposalChangeId;
}

/// <summary>
/// Error indicating a change that can't be staged into a proposal, such as an amount below zero, or a dated change on
/// an event line.
/// </summary>
/// <param name="reason">Why the change is refused.</param>
public sealed class InvalidProposalChangeError(string reason)
    : BudgetError("Budget.InvalidProposalChange", reason);

/// <summary>
/// Error indicating a list of proposals to switch on that names something that isn't a proposal's ID.
/// </summary>
/// <param name="value">The part of the list that isn't an ID.</param>
public sealed class InvalidProposalIdError(string value)
    : BudgetError("Budget.InvalidProposalId", $"\"{value}\" isn't a proposal's ID. Give the proposals' IDs, separated by commas.")
{
    /// <summary>
    /// Gets the part of the list that isn't an ID.
    /// </summary>
    public string Value { get; } = value;
}

/// <summary>
/// Error indicating a proposal can't be committed to a budget whose months are all frozen: a commit applies from the
/// current month, and the year has none left.
/// </summary>
/// <param name="year">The budget's year.</param>
public sealed class ProposalYearFrozenError(int year)
    : BudgetError("Budget.ProposalYearFrozen", $"Every month of {year} is frozen, so a proposal can't be committed to it.")
{
    /// <summary>
    /// Gets the budget's year.
    /// </summary>
    public int Year { get; } = year;
}

/// <summary>
/// Error indicating a change of who pays from a month before the current month. A frozen month never changes.
/// </summary>
/// <param name="month">The month given.</param>
public sealed class PayerChangeMonthFrozenError(int month)
    : BudgetError("Budget.PayerChangeMonthFrozen", "Who pays can only change from the current month or a later one.")
{
    /// <summary>
    /// Gets the month given.
    /// </summary>
    public int Month { get; } = month;
}

/// <summary>
/// Error indicating the agent can't suggest a change to a line: it only changes expense lines, never an income line, a
/// payslip line, a line that takes a rental share or a line the home loan works out.
/// </summary>
/// <param name="lineId">The line given.</param>
public sealed class SuggestionNotAllowedError(LineId lineId)
    : BudgetError("Budget.SuggestionNotAllowed", "The agent only suggests changes to expense lines, never to income, payslip or rental share lines, or lines the home loan works out.")
{
    /// <summary>
    /// Gets the line given.
    /// </summary>
    public LineId LineId { get; } = lineId;
}

/// <summary>
/// Error indicating a suggestion's reason is blank or longer than <see cref="Proposal.MaxReasonLength"/> characters.
/// </summary>
/// <param name="reason">The reason given.</param>
public sealed class InvalidSuggestionReasonError(string? reason)
    : BudgetError("Budget.InvalidSuggestionReason", $"A suggestion needs a reason, of at most {Proposal.MaxReasonLength} characters.")
{
    /// <summary>
    /// Gets the reason given.
    /// </summary>
    public string? Reason { get; } = reason;
}

/// <summary>
/// Why one of the agent's model passes gave nothing. The problems the pass was for are queued for the next run.
/// </summary>
public enum ModelPassFailure
{
    /// <summary>The model server didn't answer.</summary>
    Unavailable,

    /// <summary>The model took longer than the pass may.</summary>
    TimedOut,

    /// <summary>The model answered, but not in the structure asked for.</summary>
    Invalid
}

/// <summary>
/// Error indicating a model pass of the agent failed.
/// </summary>
/// <param name="failure">Why it failed.</param>
public sealed class ModelPassError(ModelPassFailure failure)
    : BudgetError("Budget.ModelPassFailed", $"The model pass failed: {failure}.")
{
    /// <summary>
    /// Gets why the pass failed.
    /// </summary>
    public ModelPassFailure Failure { get; } = failure;
}

/// <summary>
/// Error indicating the line has no triggered who-pays change or triggered rental share with the ID given.
/// </summary>
/// <param name="effectId">The ID given.</param>
public sealed class TriggerEffectNotFoundError(Guid effectId)
    : BudgetError("Budget.TriggerEffectNotFound", "The line has no such trigger effect.")
{
    /// <summary>
    /// Gets the ID given.
    /// </summary>
    public Guid EffectId { get; } = effectId;
}

/// <summary>
/// Error indicating a percentage's rate is below 0, above 100 or has more than four decimals, or it doesn't name
/// exactly one base.
/// </summary>
public sealed class InvalidPercentageError()
    : BudgetError("Budget.InvalidPercentage", "A percentage is a rate from 0 to 100 with up to four decimals, of exactly one base: a line (baseLineId) or a payslip's gross (basePayslipId).");

/// <summary>
/// Error indicating a line can't follow its base because the base follows the line, directly or through other lines
/// or a payslip's pay. The message names the chain.
/// </summary>
/// <param name="lineId">The line that was to follow.</param>
/// <param name="message">What names the chain, such as "Net pay follows Tithe, so Tithe can't follow Net pay."</param>
public sealed class PercentageCycleError(LineId lineId, string message)
    : BudgetError("Budget.PercentageCycle", message)
{
    /// <summary>
    /// Gets the line that was to follow.
    /// </summary>
    public LineId LineId { get; } = lineId;
}

/// <summary>
/// Error indicating an event line was asked to follow another line. An event line plans its own amounts in chosen
/// months.
/// </summary>
/// <param name="lineId">The event line.</param>
public sealed class EventLineCannotFollowError(LineId lineId)
    : BudgetError("Budget.EventLineCannotFollow", "An event line plans its own amounts in chosen months, so it can't follow another line.")
{
    /// <summary>
    /// Gets the event line.
    /// </summary>
    public LineId LineId { get; } = lineId;
}

/// <summary>
/// Error indicating a payslip's net pay was asked to follow another line. Its amount is worked out from the payslip's
/// lines.
/// </summary>
/// <param name="lineId">The net pay line.</param>
public sealed class NetPayCannotFollowError(LineId lineId)
    : BudgetError("Budget.NetPayCannotFollow", "A payslip's net pay is worked out from the payslip's lines, so it can't follow another line.")
{
    /// <summary>
    /// Gets the net pay line.
    /// </summary>
    public LineId LineId { get; } = lineId;
}

/// <summary>
/// Error indicating a line or payslip was removed while other lines follow it. The message names the followers.
/// </summary>
/// <param name="followerIds">The lines that follow.</param>
/// <param name="message">What names the followers, such as "Tithe follows Net pay. Change or clear its percentage first."</param>
public sealed class LineHasFollowersError(IReadOnlyList<LineId> followerIds, string message)
    : BudgetError("Budget.LineHasFollowers", message)
{
    /// <summary>
    /// Gets the lines that follow.
    /// </summary>
    public IReadOnlyList<LineId> FollowerIds { get; } = followerIds;
}

/// <summary>
/// Error indicating a plan change was asked of a percentage line. Its amount is worked out from its base, so change or
/// clear its percentage first.
/// </summary>
/// <param name="lineId">The line given.</param>
public sealed class LineIsCalculatedError(LineId lineId)
    : BudgetError("Budget.LineIsCalculated", "The line's amount is worked out from its base, so it takes no commits, yearly changes, seasonal variations or conditional changes. Clear its percentage first.")
{
    /// <summary>
    /// Gets the line given.
    /// </summary>
    public LineId LineId { get; } = lineId;
}

/// <summary>
/// Error indicating a line whose amount Menlo works out was chosen to follow inflation: a percentage line, a payslip's
/// net pay, a tax worked out from the last known tax, the cash or a fund of a package, the pay of an hourly rate, or the home loan's interest or capital.
/// </summary>
/// <param name="lineId">The line given.</param>
public sealed class LineCannotFollowInflationError(LineId lineId)
    : BudgetError("Budget.LineCannotFollowInflation", "Menlo works out this line's amount, so it can't follow inflation.")
{
    /// <summary>
    /// Gets the line given.
    /// </summary>
    public LineId LineId { get; } = lineId;
}

/// <summary>
/// Error indicating a typed amount, a percentage or another kind was asked of a tax line that is worked out from its
/// payslip's last known tax.
/// </summary>
/// <param name="lineId">The tax line.</param>
public sealed class LineFollowsKnownTaxError(LineId lineId)
    : BudgetError("Budget.LineFollowsKnownTax", "The line's tax is worked out from its payslip's last known tax, so it takes no typed amounts, percentage or other changes to its plan, and stays the payslip's tax. Remove the known tax on the payslip's page first.")
{
    /// <summary>
    /// Gets the tax line.
    /// </summary>
    public LineId LineId { get; } = lineId;
}

/// <summary>
/// Error indicating a known tax can't be kept: its tax line, month, amounts or top rate are wrong.
/// </summary>
/// <param name="reason">What is wrong, for the member.</param>
public sealed class InvalidKnownTaxError(string reason) : BudgetError("Budget.InvalidKnownTax", reason);

/// <summary>
/// Error indicating a payslip has no known tax from the month given.
/// </summary>
/// <param name="payslipId">The payslip.</param>
/// <param name="month">The month given.</param>
public sealed class KnownTaxNotFoundError(PayslipId payslipId, int month)
    : BudgetError("Budget.KnownTaxNotFound", "The payslip has no known tax from that month.")
{
    /// <summary>
    /// Gets the payslip.
    /// </summary>
    public PayslipId PayslipId { get; } = payslipId;

    /// <summary>
    /// Gets the month given.
    /// </summary>
    public int Month { get; } = month;
}

/// <summary>
/// Error indicating a typed amount, a percentage or another kind was asked of a line that its payslip's package or hourly
/// rate works out.
/// </summary>
/// <param name="lineId">The line.</param>
/// <param name="code">The error's code.</param>
/// <param name="message">Why, for the member.</param>
public abstract class LineFollowsPayError(LineId lineId, string code, string message) : BudgetError(code, message)
{
    /// <summary>
    /// Gets the line.
    /// </summary>
    public LineId LineId { get; } = lineId;
}

/// <summary>
/// Error indicating a typed amount, a percentage or another kind was asked of the pay that an hourly rate works out.
/// </summary>
/// <param name="lineId">The line.</param>
public sealed class LineFollowsHourlyRateError(LineId lineId)
    : LineFollowsPayError(lineId, "Budget.LineFollowsHourlyRate", "The line is worked out from its payslip's hourly rate and hours, so it takes no typed amounts, percentage or other changes to its plan, and keeps its kind on the payslip. Change the rate or the hours on the payslip's page, or stop working out the pay there.");

/// <summary>
/// Error indicating a typed amount, a percentage or another kind was asked of the cash or a fund of a payslip's package.
/// </summary>
/// <param name="lineId">The line.</param>
public sealed class LineFollowsPackageError(LineId lineId)
    : LineFollowsPayError(lineId, "Budget.LineFollowsPackage", "The line is worked out from its payslip's package, so it takes no typed amounts, percentage or other changes to its plan, and keeps its kind on the payslip. Change the package on the payslip's page, or stop working out the pay there.");

/// <summary>
/// Error indicating a payslip's package can't be kept: its amount, its month, its cash line or its funds are wrong.
/// </summary>
/// <param name="part">What is wrong.</param>
/// <param name="reason">Why, for the member.</param>
public sealed class InvalidPackageError(PackagePart part, string reason) : BudgetError("Budget.InvalidPackage", reason)
{
    /// <summary>
    /// Gets what is wrong.
    /// </summary>
    public PackagePart Part { get; } = part;
}

/// <summary>
/// A part of a payslip's package a refusal is about.
/// </summary>
public enum PackagePart
{
    /// <summary>The month a package is from.</summary>
    Month,

    /// <summary>The package's amount.</summary>
    Amount,

    /// <summary>The line for the cash.</summary>
    Cash,

    /// <summary>The funds.</summary>
    Funds
}

/// <summary>
/// Error indicating a payslip's pay isn't worked out from a package.
/// </summary>
/// <param name="payslipId">The payslip.</param>
public sealed class PackageNotFoundError(PayslipId payslipId)
    : BudgetError("Budget.PackageNotFound", "The payslip has no package.")
{
    /// <summary>
    /// Gets the payslip.
    /// </summary>
    public PayslipId PayslipId { get; } = payslipId;
}

/// <summary>
/// Error indicating a payslip has no typed package from the month given.
/// </summary>
/// <param name="payslipId">The payslip.</param>
/// <param name="month">The month given.</param>
public sealed class TypedPackageNotFoundError(PayslipId payslipId, int month)
    : BudgetError("Budget.TypedPackageNotFound", "The payslip has no package typed for that month.")
{
    /// <summary>
    /// Gets the payslip.
    /// </summary>
    public PayslipId PayslipId { get; } = payslipId;

    /// <summary>
    /// Gets the month given.
    /// </summary>
    public int Month { get; } = month;
}

/// <summary>
/// Error indicating a payslip's hourly rate can't be kept: the rate, its month, its line or the hours are wrong.
/// </summary>
/// <param name="part">What is wrong.</param>
/// <param name="reason">Why, for the member.</param>
public sealed class InvalidHourlyPayError(HourlyPayPart part, string reason) : BudgetError("Budget.InvalidHourlyPay", reason)
{
    /// <summary>
    /// Gets what is wrong.
    /// </summary>
    public HourlyPayPart Part { get; } = part;
}

/// <summary>
/// A part of a payslip's hourly rate a refusal is about.
/// </summary>
public enum HourlyPayPart
{
    /// <summary>The month a rate is from.</summary>
    Month,

    /// <summary>The rate.</summary>
    Rate,

    /// <summary>The line for the pay.</summary>
    Line,

    /// <summary>The hours of a month.</summary>
    Hours
}

/// <summary>
/// Error indicating a payslip's pay isn't worked out from an hourly rate.
/// </summary>
/// <param name="payslipId">The payslip.</param>
public sealed class HourlyPayNotFoundError(PayslipId payslipId)
    : BudgetError("Budget.HourlyPayNotFound", "The payslip has no hourly rate.")
{
    /// <summary>
    /// Gets the payslip.
    /// </summary>
    public PayslipId PayslipId { get; } = payslipId;
}

/// <summary>
/// Error indicating a payslip has no hourly rate typed for the month given.
/// </summary>
/// <param name="payslipId">The payslip.</param>
/// <param name="month">The month given.</param>
public sealed class HourlyRateNotFoundError(PayslipId payslipId, int month)
    : BudgetError("Budget.HourlyRateNotFound", "The payslip has no hourly rate typed for that month.")
{
    /// <summary>
    /// Gets the payslip.
    /// </summary>
    public PayslipId PayslipId { get; } = payslipId;

    /// <summary>
    /// Gets the month given.
    /// </summary>
    public int Month { get; } = month;
}

/// <summary>
/// Error indicating a payslip's pay is already worked out the other way, from its package or its hourly rate.
/// </summary>
/// <param name="payslipId">The payslip.</param>
/// <param name="reason">Which way it is, and what to do first.</param>
public sealed class PayAlreadyWorkedOutError(PayslipId payslipId, string reason) : BudgetError("Budget.PayAlreadyWorkedOut", reason)
{
    /// <summary>
    /// Gets the payslip.
    /// </summary>
    public PayslipId PayslipId { get; } = payslipId;
}

/// <summary>
/// Error indicating a payslip's lines are typed, so there is no working out to stop.
/// </summary>
/// <param name="payslipId">The payslip.</param>
public sealed class PayNotWorkedOutError(PayslipId payslipId)
    : BudgetError("Budget.PayNotWorkedOut", "The payslip's amounts are already typed.")
{
    /// <summary>
    /// Gets the payslip.
    /// </summary>
    public PayslipId PayslipId { get; } = payslipId;
}
