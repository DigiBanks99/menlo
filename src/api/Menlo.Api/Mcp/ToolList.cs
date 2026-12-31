using Menlo.Api.Budget;
using Menlo.Application.Budget;
using Menlo.Lib.Budget.Errors;
using ModelContextProtocol;
using System.Text.Json.Serialization;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Mcp;

/// <summary>
/// The list convention every write tool of the connector shares. A tool takes the year, the budget's version from
/// <c>get_budget</c> and a list of items. Each item is checked on its own against the budget as the items before it
/// left it. The accepted items are saved together in one save; a refused item changes nothing and comes back with its
/// position, the thing it names and the reason. The answer lists every item in order and carries the budget's new
/// version, so the next call needs no fresh read. A missing or stale version refuses the whole call and saves nothing.
/// </summary>
/// <remarks>
/// A tool supplies only what is its own: the <c>apply</c> function that checks one item and, when it is accepted,
/// changes the loaded budget without saving (the handlers' <c>save: false</c>). This class does the rest.
/// </remarks>
public sealed class ToolList(IBudgetContext context)
{
    /// <summary>
    /// Runs a list through its tool.
    /// </summary>
    /// <typeparam name="TItem">The kind of item the tool takes.</typeparam>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="version">The budget's version the caller read.</param>
    /// <param name="items">The items, in the order the caller gave them.</param>
    /// <param name="apply">Checks one item and, when it is accepted, applies it to the loaded budget without saving.
    /// It gets the item and its position, and answers with <see cref="ItemAnswer.Ok"/> or one of the
    /// <c>Refused</c> answers. A <see cref="McpException"/> it throws refuses that item with its message.</param>
    /// <param name="cancellationToken">A token to cancel the call.</param>
    /// <returns>The answer for every item, and the budget's new version.</returns>
    /// <exception cref="McpException">The list is empty, the year has no budget, or the version is missing or isn't the
    /// budget's current one, or the budget changed before the save. Nothing was saved.</exception>
    public async Task<ListAnswer> RunAsync<TItem>(
        int year,
        string? version,
        IReadOnlyList<TItem>? items,
        Func<TItem, int, Task<ItemAnswer>> apply,
        CancellationToken cancellationToken)
    {
        if (items is null || items.Count == 0 || items.Any(item => item is null))
        {
            throw new McpException("items must list at least one item, and none may be empty.");
        }

        BudgetAggregate budget = await BudgetImport.LoadToChangeAsync(context, year, version, cancellationToken);

        List<ItemAnswer> answers = [];
        for (int position = 0; position < items.Count; position++)
        {
            try
            {
                answers.Add(await apply(items[position], position));
            }
            catch (McpException exception)
            {
                answers.Add(ItemAnswer.Refused(position, id: null, name: null, exception.Message));
            }
        }

        int saved = answers.Count(answer => answer.Status == ItemAnswer.OkStatus);
        if (saved > 0)
        {
            try
            {
                await context.SaveChangesAsync(cancellationToken);
            }
            catch (Exception exception) when (BudgetConflicts.IsConflict(exception))
            {
                // The loaded version is the one the save writes against, so a change since the load fails the save
                throw BudgetImport.StaleVersionRefused();
            }
        }

        return new ListAnswer(context.VersionOf(budget), saved, answers.Count - saved, answers);
    }

    /// <summary>Why a tax line worked out from a known tax takes no typed amounts and no percentage, and who can change that.</summary>
    private const string FollowsKnownTax = "The line's tax is worked out from its payslip's last known tax, so it takes no typed amounts and no percentage, and stays the payslip's tax. A member can remove the known tax in Menlo, on the payslip's page. No tool can.";

    /// <summary>Why the cash and the funds of a payslip's package take no typed amounts and no percentage, and who can change that.</summary>
    private const string FollowsPackage = "The line is worked out from its payslip's package, so it takes no typed amounts and no percentage, and keeps its kind on the payslip. A member can change the package in Menlo, on the payslip's page. No tool can.";

    /// <summary>Why the pay a payslip's hourly rate works out takes no typed amounts and no percentage, and who can change that.</summary>
    private const string FollowsHourlyRate = "The line is worked out from its payslip's hourly rate and hours, so it takes no typed amounts and no percentage, and keeps its kind on the payslip. A member can change the rate and the hours in Menlo, on the payslip's page. No tool can.";

    /// <summary>
    /// Turns a domain refusal into the words of an item's refusal: what was refused, and how to correct it.
    /// </summary>
    /// <param name="error">Why the domain refused.</param>
    /// <returns>The reason.</returns>
    public static string Reason(BudgetError error) => error switch
    {
        LineNotFoundError => "No such line in this year's budget. Use ids from get_budget or add_lines for this year.",
        CategoryNotFoundError => $"{error.Message} Use ids from list_categories for this year.",
        CommitMonthFrozenError e => $"Month {e.Month} is before the current month. Use the current month or later.",
        InvalidMonthError e => $"Month {e.Month} is not valid; use 1 to 12.",
        SeasonalVariationMonthsFrozenError => $"{error.Message} Every month named is before the current month.",
        TriggerNameInOtherMonthError e => $"The budget already has a trigger named '{e.Name}' expected in month {e.ExistingMonth}. Use that trigger's id, or a different name for a different trigger.",
        TriggerMonthFrozenError e => $"{error.Message} Month {e.Month} is before the current month.",
        TriggerHasEffectsError => $"{error.Message} On a line, use remove_conditional_changes, remove_triggered_payers and remove_triggered_rental_shares, with the ids get_budget lists on it; in a proposal, use remove_proposal_changes. Make those calls before this one.",
        TriggerEffectNotFoundError => $"{error.Message} Use ids from a line's triggeredPayers or triggeredRentalShares in get_budget for this year.",
        LineIsCalculatedError => $"{error.Message} Change its percentage with change_lines (percentage), or clear it (percentage: null), then set the amount.",
        LineFollowsKnownTaxError => FollowsKnownTax,
        LineFollowsPackageError => FollowsPackage,
        LineFollowsHourlyRateError => FollowsHourlyRate,
        ProposalNotFoundError => "No such proposal in this year's budget. Use ids from list_proposals or add_proposals for this year.",
        ProposalChangeNotFoundError => "The proposal has no such change. Use the ids of its changes in list_proposals.",
        TriggeredChangeOnEventLineError => $"{error.Message} Use a line that isn't an event line.",
        HomeLoanExistsError => $"{error.Message} Read it with get_home_loan. To change it, remove it with remove_home_loan and set it up again.",
        HomeLoanRateMissingError => $"{error.Message} The member does that in the Menlo app; there is no tool for it.",
        _ => error.Message,
    };
}

/// <summary>What a write tool answers: the budget's new version, how many items were saved and refused, and each item.</summary>
/// <param name="Version">The budget's version after the call. Pass it to the next call; no <c>get_budget</c> is needed.</param>
/// <param name="Accepted">How many items were accepted and saved.</param>
/// <param name="Refused">How many items were refused and changed nothing.</param>
/// <param name="Items">An answer for each item, in the order they were given.</param>
public sealed record ListAnswer(string Version, int Accepted, int Refused, IReadOnlyList<ItemAnswer> Items);

/// <summary>
/// What a write tool answers for one item. <c>status</c> is <c>ok</c> (saved) or <c>refused</c> (nothing changed,
/// <c>reason</c> says why).
/// </summary>
/// <param name="Position">The item's place in the list, counting from 0.</param>
/// <param name="Status"><c>ok</c> or <c>refused</c>.</param>
/// <param name="Id">The id of the thing the item made or changed or, for a refused item, the one it named.</param>
/// <param name="Name">The name of the thing, when it has one.</param>
/// <param name="Created"><see langword="false"/> when the thing was already there and nothing was added.</param>
/// <param name="Months">What a line now plans for each month the item changed, where the item sets amounts.</param>
/// <param name="Code">The domain's code for the refusal, when the domain refused.</param>
/// <param name="Reason">Why the item was refused, and how to correct it.</param>
/// <param name="AlsoRemoved">The other changes that left a proposal with the one the item took out.</param>
public sealed record ItemAnswer(
    int Position,
    string Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? Id = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Created = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<PlannedMonthItem>? Months = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Code = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reason = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ProposalChangeDto>? AlsoRemoved = null)
{
    /// <summary>The status of an item that was accepted and saved.</summary>
    public const string OkStatus = "ok";

    /// <summary>The status of an item that was refused.</summary>
    public const string RefusedStatus = "refused";

    /// <summary>An item that was accepted.</summary>
    public static ItemAnswer Ok(int position, Guid id, string? name = null, bool? created = null, IReadOnlyList<PlannedMonthItem>? months = null) =>
        new(position, OkStatus, id, name, created, months);

    /// <summary>An item the tool refused, with its own words.</summary>
    public static ItemAnswer Refused(int position, Guid? id, string? name, string reason) =>
        new(position, RefusedStatus, id, name, Reason: reason);

    /// <summary>An item the domain refused.</summary>
    public static ItemAnswer Refused(int position, Guid? id, string? name, BudgetError error) =>
        new(position, RefusedStatus, id, name, Code: error.Code, Reason: ToolList.Reason(error));
}
