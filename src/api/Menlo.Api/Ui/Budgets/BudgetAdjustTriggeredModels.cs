using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Ui.Components;
using System.Globalization;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// What has to happen before a change starts, in the Adjust forms: one of the year's triggers, or a new one.
/// </summary>
/// <param name="Triggers">What can be picked: each of the year's triggers, then "a new trigger".</param>
/// <param name="Trigger">What was picked: a trigger's ID, or <see cref="NewTrigger"/>.</param>
/// <param name="NewName">The name typed for a new trigger.</param>
/// <param name="Months">The months a new trigger can be expected in: the current month to December.</param>
/// <param name="NewMonth">The month chosen for a new trigger, as the form sends it.</param>
public sealed record BudgetAdjustTriggerChoice(
    IReadOnlyList<MnlOption> Triggers,
    string Trigger,
    string NewName,
    IReadOnlyList<MnlOption> Months,
    string NewMonth)
{
    /// <summary>The form value that adds a new trigger instead of picking one.</summary>
    public const string NewTrigger = "new";

    /// <summary>The choice for a year, with what was picked and typed.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="triggers">The year's triggers.</param>
    /// <param name="currentMonth">The current month, from <see cref="BudgetCalendar.CurrentMonth"/>.</param>
    /// <param name="trigger">What was picked, as the form sent it.</param>
    /// <param name="newName">The name typed for a new trigger.</param>
    /// <param name="newMonth">The month chosen for a new trigger, as the form sent it.</param>
    public static BudgetAdjustTriggerChoice For(
        int year,
        IReadOnlyList<TriggerDto> triggers,
        DateOnly currentMonth,
        string? trigger = null,
        string? newName = null,
        string? newMonth = null)
    {
        int[] open = BudgetPlanFormModel.OpenMonths(year, currentMonth);
        string chosenMonth = newMonth is not null && open.Any(m => m.ToString(CultureInfo.InvariantCulture) == newMonth)
            ? newMonth
            : open.Length > 0 ? open[0].ToString(CultureInfo.InvariantCulture) : string.Empty;

        TriggerDto[] ordered = [.. triggers.OrderBy(t => t.ExpectedMonth).ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase)];
        MnlOption[] choices =
        [
            .. ordered.Select(t => new MnlOption(
                t.Id.ToString(),
                $"{t.Name}, {BudgetPlanFormModel.MonthName(year, t.ExpectedMonth)}{(t.State == TriggerState.Realized ? " (happened)" : string.Empty)}")),
            new MnlOption(NewTrigger, "A new trigger")
        ];

        // Without a say from the member, the first trigger is offered; a year with none offers a new one
        string picked = trigger is not null && choices.Any(c => c.Value == trigger)
            ? trigger
            : ordered.Length > 0 ? ordered[0].Id.ToString() : NewTrigger;

        return new BudgetAdjustTriggerChoice(
            choices,
            picked,
            newName ?? string.Empty,
            [.. open.Select(m => new MnlOption(m.ToString(CultureInfo.InvariantCulture), BudgetPlanFormModel.MonthName(year, m)))],
            chosenMonth);
    }
}

/// <summary>A change that follows a trigger, as the Adjust form of its kind lists it.</summary>
/// <param name="Text">What it does, such as "+10%", "Sam 60%, Alex 40%" or "30% to Cottage".</param>
/// <param name="When">What it follows, such as "once New job happens, expected September 2026".</param>
/// <param name="RemoveUrl">The address that removes the change.</param>
/// <param name="RemoveLabel">The remove button's accessible name.</param>
/// <param name="InProposal">Whether only the proposal being worked on has it.</param>
public sealed record BudgetAdjustTriggeredChange(string Text, string When, string RemoveUrl, string RemoveLabel, bool InProposal)
{
    /// <summary>The list entry for a change of a line.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="line">The line, previewed with the proposal being worked on.</param>
    /// <param name="triggers">The year's triggers.</param>
    /// <param name="triggerId">The trigger it follows.</param>
    /// <param name="text">What it does.</param>
    /// <param name="what">What the remove button calls it, given the trigger's name.</param>
    /// <param name="removeUrl">The address that removes it.</param>
    /// <param name="removes">What a removal names.</param>
    public static BudgetAdjustTriggeredChange For(
        int year,
        PlanLineDto line,
        IReadOnlyList<TriggerDto> triggers,
        Guid triggerId,
        string text,
        Func<string, string> what,
        string removeUrl,
        RemovedChangeDto removes)
    {
        TriggerDto? followed = triggers.FirstOrDefault(t => t.Id == triggerId);
        string name = followed?.Name ?? "a trigger that has gone";
        bool inProposal = BudgetAdjustRemoval.IsInProposal(line, removes);

        return new BudgetAdjustTriggeredChange(
            text,
            followed is null
                ? $"once {name} happens"
                : $"once {name} happens, expected {BudgetPlanFormModel.MonthName(year, followed.ExpectedMonth)}",
            removeUrl,
            BudgetAdjustRemoval.Label(what(name), inProposal),
            inProposal);
    }
}

/// <summary>
/// What a trigger's effect on a line reads as, in the Adjust forms and the Proposals section.
/// </summary>
public static class BudgetEffectText
{
    /// <summary>Who pays, biggest share first, such as "Sam 60%, Alex 40%".</summary>
    public static string Split(IReadOnlyList<PayerDto>? payers, IReadOnlyList<MemberDto>? members) => string.Join(
        ", ",
        (payers ?? [])
            .Select(p => (Name: members?.FirstOrDefault(m => m.Id == p.UserId)?.DisplayName ?? "a member", p.Percent))
            .OrderByDescending(p => p.Percent)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(p => $"{p.Name} {p.Percent.ToString(CultureInfo.InvariantCulture)}%"));

    /// <summary>A rental unit's share, such as "30% to Cottage".</summary>
    public static string Share(decimal? percent, Guid? unitId, IReadOnlyList<RentalUnitDto>? units) =>
        $"{(percent ?? 0).ToString("0.####", CultureInfo.InvariantCulture)}% to {units?.FirstOrDefault(u => u.Id == unitId)?.Name ?? "a rental unit"}";
}

/// <summary>
/// The payer rows of an Adjust form: who can pay, and the split shown.
/// </summary>
/// <param name="Members">The members who can pay.</param>
/// <param name="Rows">The payer rows: a split in effect, or what was typed.</param>
public sealed record BudgetAdjustSplit(IReadOnlyList<MnlOption> Members, IReadOnlyList<BudgetLinePayerInput> Rows)
{
    /// <summary>The key of the payers among a form's errors.</summary>
    public const string PayersKey = "payers";

    /// <summary>The payer rows to show: at least one.</summary>
    public IReadOnlyList<BudgetLinePayerInput> Shown => Rows.Count > 0 ? Rows : [new BudgetLinePayerInput(string.Empty, "100")];

    /// <summary>The shares' total as shown, such as "100%".</summary>
    public string Total => $"{Shown.Sum(Share).ToString(CultureInfo.InvariantCulture)}%";

    /// <summary>Whether the shares add to 100, as data-on-target.</summary>
    public string OnTarget => Shown.Sum(Share) == 100 ? "true" : "false";

    /// <summary>The payer rows a form sent. Rows with neither a member nor a share are left out.</summary>
    public static IReadOnlyList<BudgetLinePayerInput> RowsFrom(IFormCollection form)
    {
        List<BudgetLinePayerInput> rows = [];
        for (int i = 0; i < form["payerId"].Count; i++)
        {
            string member = form["payerId"][i] ?? string.Empty;
            string percent = i < form["payerPercent"].Count ? form["payerPercent"][i] ?? string.Empty : string.Empty;
            if (member.Length > 0 || percent.Trim().Length > 0)
            {
                rows.Add(new BudgetLinePayerInput(member, percent.Trim()));
            }
        }

        return rows;
    }

    /// <summary>
    /// The split in effect in a month: the previewed one when a proposal changes who pays or stages the line, else the
    /// latest stored change starting in or before the month, else the line's own.
    /// </summary>
    /// <param name="line">The line as the page shows it, previewed with the proposal being worked on.</param>
    /// <param name="stored">The line as stored, or null for a line new in the proposal.</param>
    /// <param name="month">The month, from 1 to 12.</param>
    public static IReadOnlyList<BudgetLinePayerInput> InEffect(PlanLineDto line, LineDto? stored, int month)
    {
        IReadOnlyList<PayerDto> payers = line.Payers?.FirstOrDefault(p => p.Month == month)?.Payers
            ?? stored?.PayerChanges?.Where(c => c.FromMonth <= month).MaxBy(c => c.FromMonth)?.Payers
            ?? stored?.Payers
            ?? [];

        return [.. payers.Select(p => new BudgetLinePayerInput(p.UserId.ToString(), p.Percent.ToString(CultureInfo.InvariantCulture)))];
    }

    private static int Share(BudgetLinePayerInput row) =>
        int.TryParse(row.Percent, NumberStyles.None, CultureInfo.InvariantCulture, out int percent) ? percent : 0;
}

/// <summary>
/// The "Who pays once something happens" form: the payers of one line and their shares from the month a trigger is
/// expected. It lists the changes of this kind the line already has, with a way to remove each. No planned amount changes.
/// </summary>
/// <param name="Action">Where the form posts.</param>
/// <param name="Choice">What has to happen: a trigger, or a new one.</param>
/// <param name="Split">The payer rows.</param>
/// <param name="Message">Why there is nothing to save, or null.</param>
/// <param name="Errors">What is wrong with the form.</param>
/// <param name="Changes">The line's triggered who-pays changes, earliest trigger month first.</param>
public sealed record BudgetAdjustTriggeredPayersFormModel(
    string Action,
    BudgetAdjustTriggerChoice Choice,
    BudgetAdjustSplit Split,
    string? Message,
    FormErrors Errors,
    IReadOnlyList<BudgetAdjustTriggeredChange> Changes)
{
    /// <summary>The address of the form.</summary>
    public static string FormUrl(int year, Guid lineId) => $"{BudgetAdjustPanelModel.Url(year, lineId)}/triggered-payers";

    /// <summary>The address that removes a triggered who-pays change.</summary>
    public static string RemoveUrl(int year, Guid lineId, Guid effectId) => $"{FormUrl(year, lineId)}/{effectId}";

    /// <summary>The form for a line, with what was typed and what was wrong with it.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="line">The line as the page shows it, previewed with the proposal being worked on.</param>
    /// <param name="triggers">The year's triggers.</param>
    /// <param name="members">The members who can pay.</param>
    /// <param name="choice">What has to happen.</param>
    /// <param name="rows">The payer rows: the split in effect, or what was typed.</param>
    /// <param name="errors">What is wrong with the form.</param>
    public static BudgetAdjustTriggeredPayersFormModel For(
        int year,
        PlanLineDto line,
        IReadOnlyList<TriggerDto> triggers,
        IReadOnlyList<MemberDto> members,
        BudgetAdjustTriggerChoice choice,
        IReadOnlyList<BudgetLinePayerInput> rows,
        FormErrors? errors = null) => new(
            FormUrl(year, line.Id),
            choice,
            new BudgetAdjustSplit([.. members.Select(m => new MnlOption(m.Id.ToString(), m.DisplayName))], rows),
            choice.Months.Count == 0 ? $"Every month of {year.ToString(CultureInfo.InvariantCulture)} is frozen: who pays can no longer change." : null,
            errors ?? FormErrors.None,
            [
                .. (line.TriggeredPayers ?? []).Select(p =>
                {
                    string split = BudgetEffectText.Split(p.Payers, members);
                    return BudgetAdjustTriggeredChange.For(
                        year,
                        line,
                        triggers,
                        p.TriggerId,
                        split,
                        name => $"{split} once {name} happens",
                        RemoveUrl(year, line.Id, p.Id),
                        new RemovedChangeDto(ProposalChangeKind.TriggeredPayers, Id: p.Id));
                })
            ]);
}

/// <summary>
/// The "Rental share once something happens" form: the percentage of an expense line that a rental unit carries from
/// the month a trigger is expected. It lists the changes of this kind the line already has, with a way to remove each.
/// No planned amount changes, and a share of 0 ends the unit's share.
/// </summary>
/// <param name="Action">Where the form posts.</param>
/// <param name="Choice">What has to happen: a trigger, or a new one.</param>
/// <param name="Units">The household's rental units.</param>
/// <param name="UnitId">The rental unit chosen, as the form sends it.</param>
/// <param name="Percent">The percentage typed.</param>
/// <param name="Message">Why there is nothing to save, or null.</param>
/// <param name="Errors">What is wrong with the form.</param>
/// <param name="Changes">The line's triggered rental shares, earliest trigger month first.</param>
public sealed record BudgetAdjustTriggeredRentalShareFormModel(
    string Action,
    BudgetAdjustTriggerChoice Choice,
    IReadOnlyList<MnlOption> Units,
    string UnitId,
    string Percent,
    string? Message,
    FormErrors Errors,
    IReadOnlyList<BudgetAdjustTriggeredChange> Changes)
{
    /// <summary>The address of the form.</summary>
    public static string FormUrl(int year, Guid lineId) => $"{BudgetAdjustPanelModel.Url(year, lineId)}/triggered-rental-share";

    /// <summary>The address that removes a triggered rental share.</summary>
    public static string RemoveUrl(int year, Guid lineId, Guid effectId) => $"{FormUrl(year, lineId)}/{effectId}";

    /// <summary>The form for a line, with what was typed and what was wrong with it.</summary>
    /// <param name="year">The calendar year.</param>
    /// <param name="line">The line as the page shows it, previewed with the proposal being worked on.</param>
    /// <param name="triggers">The year's triggers.</param>
    /// <param name="units">The household's rental units.</param>
    /// <param name="choice">What has to happen.</param>
    /// <param name="unitId">The rental unit chosen, or null for the first.</param>
    /// <param name="percent">The percentage typed.</param>
    /// <param name="errors">What is wrong with the form.</param>
    public static BudgetAdjustTriggeredRentalShareFormModel For(
        int year,
        PlanLineDto line,
        IReadOnlyList<TriggerDto> triggers,
        IReadOnlyList<RentalUnitDto> units,
        BudgetAdjustTriggerChoice choice,
        string? unitId = null,
        string? percent = null,
        FormErrors? errors = null) => new(
            FormUrl(year, line.Id),
            choice,
            [.. units.Select(u => new MnlOption(u.Id.ToString(), u.Name))],
            unitId is not null && units.Any(u => u.Id.ToString() == unitId) ? unitId : units.FirstOrDefault()?.Id.ToString() ?? string.Empty,
            percent ?? string.Empty,
            units.Count == 0
                ? "Add a rental unit in the Year tools first."
                : choice.Months.Count == 0 ? $"Every month of {year.ToString(CultureInfo.InvariantCulture)} is frozen: a rental share can no longer change." : null,
            errors ?? FormErrors.None,
            [
                .. (line.TriggeredRentalShares ?? []).Select(s =>
                {
                    string share = BudgetEffectText.Share(s.Percent, s.RentalUnitId, units);
                    return BudgetAdjustTriggeredChange.For(
                        year,
                        line,
                        triggers,
                        s.TriggerId,
                        share,
                        name => $"{share} once {name} happens",
                        RemoveUrl(year, line.Id, s.Id),
                        new RemovedChangeDto(ProposalChangeKind.TriggeredRentalShare, Id: s.Id));
                })
            ]);
}
