using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget;

/// <summary>
/// What one line, or one category with unsorted payments, does to a month's net.
/// </summary>
/// <param name="Name">The line's name, or the category's.</param>
/// <param name="Amount">What it adds to the net: an overspend is negative.</param>
public sealed record NetEffect(string Name, decimal Amount);

/// <summary>
/// What a month is heading for: its net when every line comes in at its plan, or at what is recorded when that is
/// already larger. Unlike the net in a month's table, it can be judged while the month is open.
/// </summary>
/// <param name="Planned">The net the month plans.</param>
/// <param name="Expected">The net the month is heading for.</param>
/// <param name="Band">How the expected net compares with the planned one. A higher net is better.</param>
/// <param name="Effects">What makes the difference, largest first. The amounts add up to <see cref="Difference"/>.</param>
public sealed record ExpectedNet(decimal Planned, decimal Expected, VarianceBand Band, IReadOnlyList<NetEffect> Effects)
{
    /// <summary>Gets the expected net less the planned one: negative when the month is heading for less than planned.</summary>
    public decimal Difference => Expected - Planned;

    /// <summary>
    /// Works out the household's expected net for a month.
    /// </summary>
    /// <param name="household">The household's view of the stored plan.</param>
    /// <param name="categories">The budget's categories, which name the effects of unsorted payments.</param>
    /// <param name="actuals">What the year's payments add up to for the household.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    public static ExpectedNet ForHousehold(
        BudgetView household,
        IReadOnlyCollection<Category> categories,
        Actuals actuals,
        int month)
    {
        ArgumentNullException.ThrowIfNull(household);
        ArgumentNullException.ThrowIfNull(categories);
        ArgumentNullException.ThrowIfNull(actuals);

        return For(household, household.TableLines, categories, actuals, actuals, month, _ => 1m, _ => 1m);
    }

    /// <summary>
    /// Works out one member's part of the household's expected net: what they recorded themselves, plus their share of
    /// what the household still has to come. The members' add up to the household's, whoever pays the bills.
    /// </summary>
    /// <param name="member">The member's personal view of the stored plan.</param>
    /// <param name="household">The household's view of the stored plan.</param>
    /// <param name="budget">The budget, which says who pays each line and names its categories.</param>
    /// <param name="actuals">What the year's payments add up to, by member.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    public static ExpectedNet ForMember(
        BudgetView member,
        BudgetView household,
        Entities.Budget budget,
        MemberActuals actuals,
        int month)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(household);
        ArgumentNullException.ThrowIfNull(budget);
        ArgumentNullException.ThrowIfNull(actuals);

        UserId id = member.MemberId ?? throw new ArgumentException("The view must be a member's.", nameof(member));
        Dictionary<LineId, decimal> shares = budget.Lines.ToDictionary(
            line => line.Id,
            line => line.PayersFor(month, budget.TriggerMonths).Where(payer => payer.UserId == id).Sum(payer => payer.Percent) / 100m);

        return For(
            member,
            household.TableLines,
            budget.Categories,
            actuals.For(id),
            actuals.Household,
            month,
            line => shares[line],
            RefundShareOf);

        // How much of a category's unsorted refunds the member got
        decimal RefundShareOf(CategoryId category)
        {
            decimal refunded = actuals.Members.Sum(other => RefundedTo(other, category));
            return refunded == 0m ? 0m : RefundedTo(id, category) / refunded;
        }

        decimal RefundedTo(UserId other, CategoryId category) => Math.Min(0m, SpentUnsorted(actuals.For(other), category, month));
    }

    // The household's part is all of it, and a member's is their own payments and their share of what is still to come.
    // Nothing is rounded, so the members' parts add up
    private static ExpectedNet For(
        BudgetView view,
        IReadOnlyList<ViewLine> householdLines,
        IReadOnlyCollection<Category> categories,
        Actuals own,
        Actuals everyone,
        int month,
        Func<LineId, decimal> shareOf,
        Func<CategoryId, decimal> refundShareOf)
    {
        ILookup<CategoryId, LineFigures> lines = householdLines
            .Select(line => LineFigures.Of(line, own, everyone, month, shareOf(line.LineId)))
            .ToLookup(line => line.CategoryId);

        List<NetEffect> effects = [];
        foreach (Category category in categories)
        {
            LineFigures[] held = [.. lines[category.Id]];
            effects.AddRange(everyone.UnsortedFor(category.Id, month) is null
                ? held.Select(line => new NetEffect(line.Name, line.Effect))
                : [WithUnsorted(category, held)]);
        }

        decimal planned = view.Totals.NetPlanned[month - 1];
        decimal expected = planned + effects.Sum(effect => effect.Amount);

        return new ExpectedNet(
            planned,
            expected,
            VarianceBands.Judge(LineDirection.Income, planned, expected),
            [
                .. effects
                    .Where(effect => Math.Round(effect.Amount, 2) != 0m)
                    .OrderByDescending(effect => Math.Abs(effect.Amount))
                    .ThenBy(effect => effect.Name, StringComparer.OrdinalIgnoreCase)
            ]);

        // Unsorted payments are most likely for the category's own lines, so they use up what is still to come on those
        // before they count as more. Which line they are for isn't known, so the category answers for all of its lines.
        NetEffect WithUnsorted(Category category, LineFigures[] held)
        {
            decimal spent = Over(LineDirection.Expense, SpentUnsorted(own, category.Id, month), SpentUnsorted(everyone, category.Id, month));
            decimal received = Over(LineDirection.Income, own.UnsortedIncomeFor(category.Id, month), everyone.UnsortedIncomeFor(category.Id, month));

            return new NetEffect(category.Name, received - spent);

            // How much more than planned the view's part of the lines in a direction counts as
            decimal Over(LineDirection direction, decimal ownUnsorted, decimal unsorted)
            {
                LineFigures[] facing = [.. held.Where(line => line.Direction == direction)];
                decimal toCome = facing.Sum(line => line.StillToCome);
                decimal left = Math.Max(0m, toCome - unsorted);

                // With nothing still to come, only a refund leaves anything. It adds nothing until it is sorted, so it
                // is taken back from who got it
                decimal ownLeft = toCome == 0m
                    ? left == 0m ? 0m : left * refundShareOf(category.Id)
                    : facing.Sum(line => line.StillToCome * line.Share) * left / toCome;

                return facing.Sum(line => line.Recorded - line.Planned) + ownUnsorted + ownLeft;
            }
        }
    }

    // What is unsorted on a category as an expense, less its refunds
    private static decimal SpentUnsorted(Actuals actuals, CategoryId category, int month) =>
        (actuals.UnsortedFor(category, month) ?? 0m) - actuals.UnsortedIncomeFor(category, month);

    // One line's month: the view's part of its plan, what the view recorded on it, what the household still has to come
    // and the view's share of that
    private sealed record LineFigures(
        string Name,
        CategoryId CategoryId,
        LineDirection Direction,
        decimal Planned,
        decimal Recorded,
        decimal StillToCome,
        decimal Share)
    {
        public decimal Effect
        {
            get
            {
                decimal more = Recorded + (StillToCome * Share) - Planned;
                return Direction == LineDirection.Income ? more : -more;
            }
        }

        public static LineFigures Of(ViewLine line, Actuals own, Actuals everyone, int month, decimal share)
        {
            decimal planned = line.Planned[month - 1];
            decimal recorded = everyone.ForLine(line.LineId, month) ?? 0m;
            decimal stillToCome = everyone.IsNothingThisMonth(line.LineId, month) ? 0m : Math.Max(0m, planned - recorded);

            return new LineFigures(
                line.Name,
                line.CategoryId,
                line.Direction,
                planned * share,
                own.ForLine(line.LineId, month) ?? 0m,
                stillToCome,
                share);
        }
    }
}
