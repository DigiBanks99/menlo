using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;

namespace Menlo.Lib.Budget.Entities;

/// <summary>
/// New values for a change staged into a proposal. What is left out, <see langword="null"/> here, stays as it is.
/// </summary>
/// <param name="Month">The month, from 1 to 12, the change is in or starts in, or a trigger is expected in.</param>
/// <param name="Amount">The amount. It takes the place of a percentage where a change has one or the other.</param>
/// <param name="Percent">The percentage a change rises by, which takes the place of an amount, or a rental unit's share.</param>
/// <param name="TriggerId">The trigger the change follows.</param>
/// <param name="Payers">Who pays, with their shares.</param>
/// <param name="Months">The months a seasonal variation shapes.</param>
/// <param name="RentalUnitId">The rental unit a share belongs to.</param>
/// <param name="Percentage">The percentage of a base a line plans, or that it plans none.</param>
/// <param name="Name">The name of a new line or a trigger.</param>
/// <param name="LineType">The type of a new line.</param>
/// <param name="Beneficiary">Who a new line is for.</param>
public sealed record ProposalChangeEdit(
    int? Month = null,
    Money? Amount = null,
    decimal? Percent = null,
    TriggerId? TriggerId = null,
    IReadOnlyList<Payer>? Payers = null,
    IReadOnlyCollection<int>? Months = null,
    RentalUnitId? RentalUnitId = null,
    PercentageChange? Percentage = null,
    string? Name = null,
    LineType? LineType = null,
    Beneficiary? Beneficiary = null)
{
    /// <summary>
    /// Why a kind of change can't be edited this way, or <see langword="null"/> when it can: nothing is given, or something
    /// is given that the kind doesn't have.
    /// </summary>
    internal string? ProblemFor(ProposalChangeKind kind)
    {
        if (kind == ProposalChangeKind.Removal)
        {
            return "A removal has no values to change. Take it out of the proposal instead.";
        }

        string[] given =
        [
            .. new (string Name, bool Given)[]
            {
                (nameof(Month), Month is not null),
                (nameof(Amount), Amount is not null),
                (nameof(Percent), Percent is not null),
                (nameof(TriggerId), TriggerId is not null),
                (nameof(Payers), Payers is not null),
                (nameof(Months), Months is not null),
                (nameof(RentalUnitId), RentalUnitId is not null),
                (nameof(Percentage), Percentage is not null),
                (nameof(Name), Name is not null),
                (nameof(LineType), LineType is not null),
                (nameof(Beneficiary), Beneficiary is not null)
            }.Where(value => value.Given).Select(value => value.Name)
        ];
        string[] has = kind switch
        {
            ProposalChangeKind.DatedChange or ProposalChangeKind.EventAmount or ProposalChangeKind.Override => [nameof(Month), nameof(Amount)],
            ProposalChangeKind.YearlyChange => [nameof(Month), nameof(Percent), nameof(Amount)],
            ProposalChangeKind.SeasonalVariation => [nameof(Months), nameof(Percent), nameof(Amount)],
            ProposalChangeKind.ConditionalChange => [nameof(TriggerId), nameof(Percent), nameof(Amount)],
            ProposalChangeKind.PayersChange => [nameof(Month), nameof(Payers)],
            ProposalChangeKind.TriggeredPayers => [nameof(TriggerId), nameof(Payers)],
            ProposalChangeKind.RentalShareChange => [nameof(Month), nameof(RentalUnitId), nameof(Percent)],
            ProposalChangeKind.TriggeredRentalShare => [nameof(TriggerId), nameof(RentalUnitId), nameof(Percent)],
            ProposalChangeKind.PercentageChange => [nameof(Percentage)],
            ProposalChangeKind.NewTrigger or ProposalChangeKind.TriggerChange => [nameof(Month), nameof(Name)],
            _ => [nameof(Name), nameof(LineType), nameof(Payers), nameof(Beneficiary)]
        };
        string canChange = $"This change can be edited by its {Listed(has)}.";

        return given.Length == 0
            ? $"Nothing to change. {canChange}"
            : given.Except(has).ToArray() is { Length: > 0 } unknown
                ? $"This change has no {Listed(unknown)}. {canChange}"
                : null;
    }

    private static string Listed(string[] names)
    {
        string[] shown = [.. names.Select(name => char.ToLowerInvariant(name[0]) + name[1..])];

        return shown.Length == 1 ? shown[0] : $"{string.Join(", ", shown[..^1])} or {shown[^1]}";
    }
}
