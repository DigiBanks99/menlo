using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.GlobalVariables.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// What a member gives to set up the home loan.
/// </summary>
/// <param name="Owed">What is owed, after the month's debit order.</param>
/// <param name="OwedAtEndOf">The month at the end of which it is owed. Its day doesn't matter.</param>
/// <param name="MonthsLeft">The months left after that month.</param>
/// <param name="Rates">The interest rates, from the global variables, in any order.</param>
/// <param name="Interest">The line for the interest.</param>
/// <param name="Capital">The line for the capital.</param>
/// <param name="ExtraPayments">The line for extra payments, or <see langword="null"/> for none.</param>
/// <param name="HomeownersInsurance">The line for the homeowner's insurance, or <see langword="null"/> for none.</param>
/// <param name="BondInsurance">The line for the bond insurance, or <see langword="null"/> for none.</param>
/// <param name="MonthlyFee">The line for the bank's monthly fee, or <see langword="null"/> for none.</param>
/// <param name="Payers">Who pays for the new lines. It is only looked at when there is one.</param>
/// <param name="CategoryName">The top-level category for the new lines, or <see langword="null"/> for
/// <see cref="Budget.HomeLoanCategoryName"/>.</param>
/// <param name="RentalShare">The share of the interest and the homeowner's insurance a rental unit carries, or
/// <see langword="null"/> for none.</param>
public sealed record HomeLoanSetup(
    Money Owed,
    DateOnly OwedAtEndOf,
    int MonthsLeft,
    IReadOnlyCollection<Dated<InterestRate>> Rates,
    HomeLoanLineChoice Interest,
    HomeLoanLineChoice Capital,
    HomeLoanLineChoice? ExtraPayments,
    HomeLoanLineChoice? HomeownersInsurance,
    HomeLoanLineChoice? BondInsurance,
    HomeLoanLineChoice? MonthlyFee,
    IReadOnlyList<Payer> Payers,
    string? CategoryName = null,
    HomeLoanRentalShare? RentalShare = null)
{
    /// <summary>
    /// Gets the lines the member chose, with what each is for.
    /// </summary>
    internal IEnumerable<(HomeLoanLineKind Kind, HomeLoanLineChoice Choice)> Choices()
    {
        yield return (HomeLoanLineKind.Interest, Interest);
        yield return (HomeLoanLineKind.Capital, Capital);
        if (ExtraPayments is { } extra)
        {
            yield return (HomeLoanLineKind.ExtraPayments, extra);
        }

        if (HomeownersInsurance is { } homeowners)
        {
            yield return (HomeLoanLineKind.HomeownersInsurance, homeowners);
        }

        if (BondInsurance is { } bond)
        {
            yield return (HomeLoanLineKind.BondInsurance, bond);
        }

        if (MonthlyFee is { } fee)
        {
            yield return (HomeLoanLineKind.MonthlyFee, fee);
        }
    }
}

/// <summary>
/// The share of the home loan a rental unit carries: of the interest and the homeowner's insurance, and nothing else.
/// </summary>
/// <param name="RentalUnitId">The rental unit.</param>
/// <param name="Percent">The percentage of each line, from 0 to 100.</param>
public sealed record HomeLoanRentalShare(RentalUnitId RentalUnitId, decimal Percent);

/// <summary>
/// Where a line of the home loan comes from.
/// </summary>
public union HomeLoanLineChoice(NewHomeLoanLine, ExistingHomeLoanLine);

/// <summary>
/// A line that is made for the home loan.
/// </summary>
/// <param name="Amount">What it plans each month from the first open month, or <see langword="null"/> for nothing yet. The
/// interest and the capital are worked out, so theirs isn't looked at.</param>
public sealed record NewHomeLoanLine(Money? Amount = null);

/// <summary>
/// A line the budget already has.
/// </summary>
/// <param name="LineId">The line.</param>
public sealed record ExistingHomeLoanLine(LineId LineId);
