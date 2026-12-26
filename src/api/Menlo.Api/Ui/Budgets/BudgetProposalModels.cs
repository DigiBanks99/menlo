using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget.Entities;
using Menlo.Ui.Utilities;
using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// What the side rail's Proposals section shows: the year's proposals by name, and the form that creates one.
/// </summary>
/// <param name="Items">The proposals; empty while there are none.</param>
/// <param name="Add">The form that creates a proposal.</param>
/// <param name="Empty">What the list says while it is empty, or null while there are proposals.</param>
/// <param name="Agent">The agent's Check now and notices at the head of the section, or null when its status isn't loaded.</param>
public sealed record BudgetProposalsModel(IReadOnlyList<BudgetProposalItem> Items, BudgetProposalAddFormModel Add, string? Empty, BudgetAgentModel? Agent = null)
{
    /// <summary>The address of a year's proposals.</summary>
    public static string BaseUrl(int year) => $"{BudgetQuery.Path}/{year.ToString(CultureInfo.InvariantCulture)}/proposals";

    /// <summary>The address of one proposal.</summary>
    public static string Url(int year, Guid proposalId) => $"{BaseUrl(year)}/{proposalId}";

    /// <summary>The address that starts working on a proposal.</summary>
    public static string WorkUrl(int year, Guid proposalId) => $"{Url(year, proposalId)}/work";

    /// <summary>The address that stops working on the year's proposal, so saves go to the plan again.</summary>
    public static string StopWorkUrl(int year) => $"{BaseUrl(year)}/work";

    /// <summary>The address that switches a proposal on (POST) or off (DELETE).</summary>
    public static string SwitchUrl(int year, Guid proposalId) => $"{Url(year, proposalId)}/on";

    /// <summary>The address that commits a proposal.</summary>
    public static string CommitUrl(int year, Guid proposalId) => $"{Url(year, proposalId)}/commit";

    /// <summary>The address that takes one change out of a proposal.</summary>
    public static string ChangeUrl(int year, Guid proposalId, Guid changeId) => $"{Url(year, proposalId)}/changes/{changeId}";

    /// <summary>The address that switches every proposal of the year off.</summary>
    public static string SwitchOffAllUrl(int year) => $"{BaseUrl(year)}/on";

    /// <summary>The section for a year's proposals.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="proposals">The year's proposals.</param>
    /// <param name="emptyText">What the list says while there are no proposals.</param>
    /// <param name="workingId">The proposal the member is working on, or null when they work on the plan.</param>
    /// <param name="switchedOn">The proposals the member has switched on.</param>
    /// <param name="previewed">What the page's preview says of each proposal it applied or blocked, or null when
    /// nothing is previewed.</param>
    /// <param name="plan">The plan, whose lines name what each staged change is to, or null.</param>
    /// <param name="agent">How the agent stands, or null when it isn't loaded.</param>
    /// <param name="rentalUnits">The household's rental units, which name who a rental share goes to, or null.</param>
    /// <param name="members">The members who have signed in, who name who pays, or null.</param>
    public static BudgetProposalsModel For(
        int year,
        IReadOnlyList<ProposalDto> proposals,
        string emptyText,
        Guid? workingId = null,
        IReadOnlyCollection<Guid>? switchedOn = null,
        IReadOnlyList<PreviewProposalDto>? previewed = null,
        PlanDto? plan = null,
        AgentStatusDto? agent = null,
        IReadOnlyList<RentalUnitDto>? rentalUnits = null,
        IReadOnlyList<MemberDto>? members = null) =>
        new(
            [.. proposals.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.Id)
                .Select(p => BudgetProposalItem.For(
                    year,
                    p,
                    p.Id == workingId,
                    switchedOn?.Contains(p.Id) ?? false,
                    previewed?.FirstOrDefault(v => v.Id == p.Id)?.Conflict,
                    plan,
                    rentalUnits,
                    members))],
            BudgetProposalAddFormModel.For(year),
            proposals.Count == 0 ? emptyText : null,
            agent is null ? null : BudgetAgentModel.For(year, agent));
}

/// <summary>
/// A proposal in the list.
/// </summary>
/// <param name="Id">The proposal's ID.</param>
/// <param name="Name">Its name.</param>
/// <param name="ChangeSummary">How many changes it holds, such as "2 changes".</param>
/// <param name="EditUrl">The address of its rename form.</param>
/// <param name="DismissUrl">The address that dismisses it.</param>
/// <param name="EditLabel">The rename button's accessible name.</param>
/// <param name="DismissLabel">The dismiss button's accessible name.</param>
/// <param name="DismissConfirm">What the dismiss button asks before it dismisses the proposal.</param>
/// <param name="IsWorking">Whether the member is working on it, so their saves are staged into it.</param>
/// <param name="WorkUrl">The address that starts working on it, or stops while it is being worked on.</param>
/// <param name="WorkLabel">The work button's accessible name.</param>
/// <param name="IsOn">Whether the member has switched it on, so the grid previews it.</param>
/// <param name="SwitchUrl">The address that switches it on, or off while it is on.</param>
/// <param name="SwitchLabel">The switch button's accessible name.</param>
/// <param name="Blocked">Why the preview leaves its changes out, or null when nothing blocks it.</param>
/// <param name="Changes">The changes staged into it, each with the button that takes it out.</param>
/// <param name="CommitUrl">The address that commits it.</param>
/// <param name="CommitLabel">The commit button's accessible name.</param>
/// <param name="CommitConfirm">What the commit button asks before it commits the proposal.</param>
/// <param name="Suggestion">The agent's marker and reason when the agent wrote it, or null for a member's proposal.</param>
public sealed record BudgetProposalItem(
    Guid Id,
    string Name,
    string ChangeSummary,
    string EditUrl,
    string DismissUrl,
    string EditLabel,
    string DismissLabel,
    string DismissConfirm,
    bool IsWorking = false,
    string WorkUrl = "",
    string WorkLabel = "",
    bool IsOn = false,
    string SwitchUrl = "",
    string SwitchLabel = "",
    string? Blocked = null,
    IReadOnlyList<BudgetProposalChangeItem>? Changes = null,
    string CommitUrl = "",
    string CommitLabel = "",
    string CommitConfirm = "",
    BudgetSuggestionItem? Suggestion = null)
{
    /// <summary>The value of the row's data-agent: "true" while the agent wrote the proposal.</summary>
    public string FromAgent => Suggestion is null ? "false" : "true";

    /// <summary>Whether it holds a change to list or commit.</summary>
    public bool HasChanges => Changes is { Count: > 0 };

    /// <summary>The value of the row's data-on: "true" while the member has it switched on.</summary>
    public string On => IsOn ? "true" : "false";

    /// <summary>The value of the row's data-working: "true" while the member is working on it.</summary>
    public string Working => IsWorking ? "true" : "false";

    /// <summary>The list row for a proposal.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="proposal">The proposal.</param>
    /// <param name="isWorking">Whether the member is working on it.</param>
    /// <param name="isOn">Whether the member has switched it on.</param>
    /// <param name="conflict">What blocks it in the preview, or null.</param>
    /// <param name="plan">The plan, whose lines name what each change is to, or null.</param>
    /// <param name="rentalUnits">The household's rental units, which name who a rental share goes to, or null.</param>
    /// <param name="members">The members who have signed in, who name who pays, or null.</param>
    public static BudgetProposalItem For(
        int year,
        ProposalDto proposal,
        bool isWorking = false,
        bool isOn = false,
        ProposalConflictDto? conflict = null,
        PlanDto? plan = null,
        IReadOnlyList<RentalUnitDto>? rentalUnits = null,
        IReadOnlyList<MemberDto>? members = null)
    {
        string url = BudgetProposalsModel.Url(year, proposal.Id);

        return new BudgetProposalItem(
            proposal.Id,
            proposal.Name,
            Summary(proposal.Changes?.Count ?? 0),
            $"{url}/edit",
            url,
            $"Rename {proposal.Name}",
            $"Dismiss {proposal.Name}",
            $"Dismiss {proposal.Name} and the changes in it? The plan stays as it is.",
            isWorking,
            isWorking ? BudgetProposalsModel.StopWorkUrl(year) : BudgetProposalsModel.WorkUrl(year, proposal.Id),
            isWorking ? $"Stop working on {proposal.Name}" : $"Work on {proposal.Name}",
            isOn,
            BudgetProposalsModel.SwitchUrl(year, proposal.Id),
            isOn ? $"Switch off {proposal.Name}" : $"Switch on {proposal.Name}",
            conflict is null ? null : BlockedText(year, conflict),
            [.. (proposal.Changes ?? []).Select(change => BudgetProposalChangeItem.For(year, proposal, change, plan, rentalUnits, members))],
            BudgetProposalsModel.CommitUrl(year, proposal.Id),
            $"Commit {proposal.Name}",
            $"Commit {proposal.Name}? Its changes go into the plan from this month, and the proposal is deleted.",
            proposal.Suggestion is { } suggestion ? BudgetSuggestionItem.For(suggestion) : null);
    }

    /// <summary>
    /// Why a proposal is blocked: the proposal switched on before it, the line and the months they both change, the trigger
    /// they both change, or the
    /// line that would follow itself.
    /// </summary>
    public static string BlockedText(int year, ProposalConflictDto conflict) => conflict switch
    {
        { Loop: true, ProposalName: null } =>
            $"Blocked: {conflict.LineName} would follow itself. Take its percentage out, or change what it follows.",
        { Loop: true } =>
            $"Blocked: with {conflict.ProposalName}, {conflict.LineName} would follow itself. Switch {conflict.ProposalName} off to preview it.",
        { TriggerName: { } trigger } =>
            $"Blocked: it changes the trigger {trigger}, as {conflict.ProposalName} does. Switch {conflict.ProposalName} off to preview it.",
        _ => $"Blocked: it changes {conflict.LineName} in {MonthsText(year, conflict.Months)}, as {conflict.ProposalName} does. "
            + $"Switch {conflict.ProposalName} off to preview it."
    };

    // "June", "June to December" for a run of months, otherwise each month by name
    private static string MonthsText(int year, IReadOnlyList<int> months)
    {
        string Name(int month) => new DateOnly(year, month, 1).ToString("MMMM", CultureInfo.InvariantCulture);
        int[] ordered = [.. months.Distinct().Order()];

        return ordered switch
        {
            [] => "the same months",
            [var only] => Name(only),
            _ when ordered[^1] - ordered[0] == ordered.Length - 1 => $"{Name(ordered[0])} to {Name(ordered[^1])}",
            _ => string.Join(", ", ordered.Select(Name))
        };
    }

    private static string Summary(int count) => count switch
    {
        0 => "No changes yet",
        1 => "1 change",
        _ => $"{count.ToString(CultureInfo.InvariantCulture)} changes"
    };
}

/// <summary>
/// The agent's marker on a proposal it wrote.
/// </summary>
/// <param name="Marker">The marker's text: "Suggested by the agent".</param>
/// <param name="Trigger">What the agent noticed, in a few words.</param>
/// <param name="Reason">Why it was suggested: what it noticed and the figures behind it.</param>
public sealed record BudgetSuggestionItem(string Marker, string Trigger, string Reason)
{
    /// <summary>The marker every suggestion carries.</summary>
    public const string AgentMarker = "Suggested by the agent";

    /// <summary>The marker for a suggestion.</summary>
    public static BudgetSuggestionItem For(SuggestionDto suggestion) =>
        new(AgentMarker, TriggerText(suggestion.Trigger), suggestion.Reason);

    private static string TriggerText(SuggestionTrigger trigger) => trigger switch
    {
        SuggestionTrigger.VariableOverTrend => "Running over its trend",
        SuggestionTrigger.VariableUnderTrend => "Running under its trend",
        SuggestionTrigger.ProvisionOver => "Provision going over",
        SuggestionTrigger.FixedAmountChanged => "Paid at a new amount",
        SuggestionTrigger.EventMissed => "Nothing recorded for the event",
        SuggestionTrigger.NetFollow or SuggestionTrigger.NetCut or SuggestionTrigger.NetPause
            or SuggestionTrigger.NetWhoPays or SuggestionTrigger.NetMoveMoney => "A net would go below zero",
        _ => "Noticed by the agent"
    };
}

/// <summary>
/// A change staged into a proposal, as the list shows it.
/// </summary>
/// <param name="Id">The change's ID.</param>
/// <param name="Text">What it does, such as "Rent: R9 000 from June".</param>
/// <param name="TakeOutUrl">The address that takes it out of the proposal.</param>
/// <param name="TakeOutLabel">The take-out button's accessible name.</param>
public sealed record BudgetProposalChangeItem(Guid Id, string Text, string TakeOutUrl, string TakeOutLabel)
{
    /// <summary>The list entry for a change.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="proposal">The proposal holding it.</param>
    /// <param name="change">The change.</param>
    /// <param name="plan">The plan, whose lines name what the change is to, or null.</param>
    /// <param name="rentalUnits">The household's rental units, which name who a rental share goes to, or null.</param>
    /// <param name="members">The members who have signed in, who name who pays, or null.</param>
    public static BudgetProposalChangeItem For(
        int year,
        ProposalDto proposal,
        ProposalChangeDto change,
        PlanDto? plan,
        IReadOnlyList<RentalUnitDto>? rentalUnits = null,
        IReadOnlyList<MemberDto>? members = null)
    {
        string text = TextOf(year, proposal, change, plan, rentalUnits, members);

        return new BudgetProposalChangeItem(
            change.Id,
            text,
            BudgetProposalsModel.ChangeUrl(year, proposal.Id, change.Id),
            $"Take out {text} from {proposal.Name}");
    }

    private static string TextOf(
        int year,
        ProposalDto proposal,
        ProposalChangeDto change,
        PlanDto? plan,
        IReadOnlyList<RentalUnitDto>? rentalUnits,
        IReadOnlyList<MemberDto>? members)
    {
        string line = change.Line?.Name
            ?? plan?.Categories.SelectMany(c => c.Lines).FirstOrDefault(l => l.Id == change.LineId)?.Name
            ?? proposal.Changes?.FirstOrDefault(c => c.Line is not null && c.LineId == change.LineId)?.Line?.Name
            ?? "A line";
        string Unit(Guid? id) => rentalUnits?.FirstOrDefault(u => u.Id == id)?.Name ?? "a rental unit";
        string Share(decimal? percent, Guid? unit) => $"{(percent ?? 0).ToString("0.####", CultureInfo.InvariantCulture)}% to {Unit(unit)}";
        string Split(IReadOnlyList<PayerDto>? payers) => string.Join(
            ", ",
            (payers ?? []).Select(p => $"{members?.FirstOrDefault(m => m.Id == p.UserId)?.DisplayName ?? "a member"} {p.Percent.ToString(CultureInfo.InvariantCulture)}%"));

        // A new trigger by the name the proposal gives it, another by the plan's
        string Once(Guid? triggerId)
        {
            string? name = proposal.Changes?.FirstOrDefault(c => c.Kind == ProposalChangeKind.NewTrigger && c.TriggerId == triggerId)?.Name;
            if (name is null && plan?.Triggers?.FirstOrDefault(t => t.Trigger.Id == triggerId) is { } known)
            {
                name = known.StoredName ?? known.Trigger.Name;
            }

            return $"once {name ?? "its trigger"} happens";
        }
        string Month(int? month) => month is >= 1 and <= 12
            ? new DateOnly(year, month.Value, 1).ToString("MMMM", CultureInfo.InvariantCulture)
            : "the start of the year";
        string Amount(decimal? amount) => amount is { } value ? MoneyFormat.Rand(value) : "no amount";

        return change.Kind switch
        {
            ProposalChangeKind.DatedChange => $"{line}: {Amount(change.Amount)} from {Month(change.Month)}",
            ProposalChangeKind.EventAmount => $"{line}: {Amount(change.Amount)} in {Month(change.Month)}",
            ProposalChangeKind.Override => $"{line}: {Amount(change.Amount)} in {Month(change.Month)} only",
            ProposalChangeKind.YearlyChange => $"{line}: {RateText(change.Percent, change.Amount)} every year from {Month(change.Month)}",
            ProposalChangeKind.SeasonalVariation => $"{line}: {RateText(change.Percent, change.Amount)} in {BudgetAdjustSeasonalFormModel.MonthList(change.Months ?? [])} every year",
            ProposalChangeKind.ConditionalChange => $"{line}: {RateText(change.Percent, change.Amount)} from its trigger",
            ProposalChangeKind.PayersChange => $"{line}: who pays changes from {Month(change.Month)}",
            ProposalChangeKind.RentalShareChange => $"{line}: {Share(change.Percent, change.RentalUnitId)} from {Month(change.Month)}",
            ProposalChangeKind.PercentageChange => change.Percentage is { } percentage
                ? $"{line}: {BudgetPercentageText.Of(percentage)}"
                : $"{line}: no longer a percentage",
            ProposalChangeKind.NewTrigger => $"New trigger {change.Name} in {Month(change.Month)}",
            ProposalChangeKind.TriggerChange => TriggerText(change, plan, Month),
            ProposalChangeKind.Removal => $"{line}: removes {RemovedText(change, plan, Month, Split, Share, Once)}",
            ProposalChangeKind.TriggeredPayers => $"{line}: {Split(change.Payers)} {Once(change.TriggerId)}",
            ProposalChangeKind.TriggeredRentalShare => $"{line}: {Share(change.Percent, change.RentalUnitId)} {Once(change.TriggerId)}",
            _ => $"New line {line}"
        };
    }

    // The trigger by the plan's name, moved from the plan's month, renamed, or both
    private static string TriggerText(ProposalChangeDto change, PlanDto? plan, Func<int?, string> month)
    {
        PreviewTriggerDto? stored = plan?.Triggers?.FirstOrDefault(t => t.Trigger.Id == change.TriggerId);
        string from = stored?.StoredMonth is { } was ? $" from {month(was)}" : string.Empty;
        string moved = $"moves{from} to {month(change.Month)}";

        return $"{stored?.StoredName ?? "A trigger"}: " + change switch
        {
            { Month: null } => $"renamed to {change.Name}",
            { Name: null } => moved,
            _ => $"{moved}, renamed to {change.Name}"
        };
    }

    // The plan's change as its form lists it, or its kind alone once the plan can't be read
    private static string RemovedText(
        ProposalChangeDto change,
        PlanDto? plan,
        Func<int?, string> month,
        Func<IReadOnlyList<PayerDto>?, string> split,
        Func<decimal?, Guid?, string> share,
        Func<Guid?, string> once)
    {
        RemovedChangeDto removes = change.Removes!;
        StoredChangesDto? stored = plan?.Categories.SelectMany(c => c.Lines).FirstOrDefault(l => l.Id == change.LineId)?.Stored;

        switch (removes.Kind)
        {
            case ProposalChangeKind.Override when removes.Month is { } overridden:
                return stored?.Overrides.TryGetValue(overridden, out decimal planned) == true
                    ? $"{MoneyFormat.Rand(planned)} in {month(overridden)} only"
                    : $"the amount in {month(overridden)} only";
            case ProposalChangeKind.EventAmount when removes.Month is { } eventMonth:
                return stored?.EventAmounts.TryGetValue(eventMonth, out decimal amount) == true
                    ? $"{MoneyFormat.Rand(amount)} in {month(eventMonth)}"
                    : $"the amount in {month(eventMonth)}";
            case ProposalChangeKind.YearlyChange:
                return stored?.YearlyChanges.FirstOrDefault(y => y.Id == removes.Id) is { } yearly
                    ? $"{RateText(yearly.Percent, yearly.Amount)} every year from {month(yearly.FromMonth)}"
                    : "a yearly change";
            case ProposalChangeKind.SeasonalVariation:
                return stored?.SeasonalVariations.FirstOrDefault(v => v.Id == removes.Id) is { } seasonal
                    ? $"{RateText(seasonal.Percent, seasonal.Amount)} in {BudgetAdjustSeasonalFormModel.MonthList(seasonal.Months)} every year"
                    : "a seasonal variation";
            case ProposalChangeKind.TriggeredPayers:
                return stored?.TriggeredPayers.FirstOrDefault(p => p.Id == removes.Id) is { } payers
                    ? $"{split(payers.Payers)} {once(payers.TriggerId)}"
                    : "a who-pays change that follows a trigger";
            case ProposalChangeKind.TriggeredRentalShare:
                return stored?.TriggeredRentalShares.FirstOrDefault(s => s.Id == removes.Id) is { } carried
                    ? $"{share(carried.Percent, carried.RentalUnitId)} {once(carried.TriggerId)}"
                    : "a rental share that follows a trigger";
            default:
                return stored?.ConditionalChanges.FirstOrDefault(c => c.Id == removes.Id) is { } conditional
                    ? $"{RateText(conditional.Percent, conditional.Amount)} from its trigger"
                    : "a change that follows a trigger";
        }
    }

    private static string RateText(decimal? percent, decimal? amount) => (percent, amount) switch
    {
        ({ } rate, _) => $"{(rate > 0 ? "+" : string.Empty)}{rate.ToString("0.##", CultureInfo.InvariantCulture)}%",
        (_, { } value) => $"{(value > 0 ? "+" : "\u2212")}{MoneyFormat.Rand(Math.Abs(value))}",
        _ => "a change"
    };
}

/// <summary>
/// The form that creates a proposal: a name.
/// </summary>
/// <param name="Action">Where the form posts.</param>
/// <param name="Name">The name typed.</param>
/// <param name="Errors">What is wrong with the form.</param>
public sealed record BudgetProposalAddFormModel(string Action, string Name, FormErrors Errors)
{
    /// <summary>The form for a year, empty or with what was typed.</summary>
    public static BudgetProposalAddFormModel For(int year, string? name = null, FormErrors? errors = null) =>
        new(BudgetProposalsModel.BaseUrl(year), name ?? string.Empty, errors ?? FormErrors.None);
}

/// <summary>
/// The form that renames a proposal, in place of its row.
/// </summary>
/// <param name="Id">The proposal's ID.</param>
/// <param name="Action">Where the form sends the new name.</param>
/// <param name="CancelUrl">The address of the proposal's row, which cancelling restores.</param>
/// <param name="Name">The name.</param>
/// <param name="Errors">What is wrong with the form.</param>
public sealed record BudgetProposalEditFormModel(Guid Id, string Action, string CancelUrl, string Name, FormErrors Errors)
{
    /// <summary>The form for a proposal, filled with what was typed, or with the proposal's own name.</summary>
    public static BudgetProposalEditFormModel For(int year, ProposalDto proposal, string? name = null, FormErrors? errors = null)
    {
        string url = BudgetProposalsModel.Url(year, proposal.Id);

        return new BudgetProposalEditFormModel(proposal.Id, url, url, name ?? proposal.Name, errors ?? FormErrors.None);
    }
}

/// <summary>
/// The banner over the grid while the member works on a proposal: which one, and that saves go into it.
/// </summary>
/// <param name="Name">The proposal's name.</param>
/// <param name="Title">The banner's heading, such as "Working on New school".</param>
/// <param name="Message">What working on it means.</param>
/// <param name="StopUrl">The address that stops working on it.</param>
/// <param name="StopLabel">The stop button's text.</param>
public sealed record BudgetWorkBannerModel(string Name, string Title, string Message, string StopUrl, string StopLabel)
{
    /// <summary>The banner for the proposal a member is working on in a year.</summary>
    public static BudgetWorkBannerModel For(int year, ProposalDto proposal) => new(
        proposal.Name,
        $"Working on {proposal.Name}",
        "Saves go into this proposal, not the plan. Amounts it changes show the plan's amount struck through.",
        BudgetProposalsModel.StopWorkUrl(year),
        "Stop working");
}

/// <summary>
/// The banner over the grid while proposals are switched on or being worked on: which ones the grid previews, which
/// are blocked and why, and the button that switches them all off.
/// </summary>
/// <param name="Title">The banner's heading, such as "Previewing New school and Holiday".</param>
/// <param name="Message">What previewing means.</param>
/// <param name="Blocked">Each blocked proposal, with why.</param>
/// <param name="SwitchOffUrl">The address that switches every proposal off, or null when none is on.</param>
/// <param name="SwitchOffLabel">The switch-off button's text.</param>
public sealed record BudgetPreviewBannerModel(
    string Title,
    string Message,
    IReadOnlyList<BudgetBlockedProposal> Blocked,
    string? SwitchOffUrl,
    string SwitchOffLabel)
{
    /// <summary>
    /// The banner for a year's preview, or null when nothing is switched on and nothing blocked.
    /// </summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="previewed">The proposals the preview applied or blocked, in order.</param>
    /// <param name="switchedOn">The proposals the member has switched on.</param>
    public static BudgetPreviewBannerModel? For(int year, IReadOnlyList<PreviewProposalDto>? previewed, IReadOnlyCollection<Guid> switchedOn)
    {
        if (previewed is null || switchedOn.Count == 0)
        {
            return null;
        }

        PreviewProposalDto[] on = [.. previewed.Where(p => switchedOn.Contains(p.Id))];
        PreviewProposalDto[] applied = [.. on.Where(p => !p.Blocked)];
        BudgetBlockedProposal[] blocked =
        [
            .. previewed
                .Where(p => p.Blocked && p.Conflict is not null)
                .Select(p => new BudgetBlockedProposal(p.Name, BudgetProposalItem.BlockedText(year, p.Conflict!)))
        ];

        string title = applied.Length switch
        {
            0 => "Nothing previewed",
            _ => $"Previewing {string.Join(" and ", applied.Select(p => p.Name))}"
        };

        return new BudgetPreviewBannerModel(
            title,
            "The grid shows the plan with these proposals applied. Nothing is saved to the plan.",
            blocked,
            BudgetProposalsModel.SwitchOffAllUrl(year),
            switchedOn.Count == 1 ? "Switch off" : "Switch all off");
    }
}

/// <summary>
/// A proposal the preview left out, and why.
/// </summary>
/// <param name="Name">The proposal's name.</param>
/// <param name="Reason">Why it is blocked.</param>
public sealed record BudgetBlockedProposal(string Name, string Reason);
