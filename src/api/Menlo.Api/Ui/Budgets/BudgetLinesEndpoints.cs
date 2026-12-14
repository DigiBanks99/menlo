using CSharpFunctionalExtensions;
using Menlo.Api.Auth;
using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Ui.Components;
using Microsoft.AspNetCore.Mvc;
using static Menlo.Api.Ui.Budgets.BudgetResponses;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The budget page's line panel, opened from a category's form: it adds a line, or changes, moves or removes one. It
/// calls the same handlers as the JSON line endpoints. A change closes the panel and reloads the budget frame, which
/// keeps the category's form open. While the member works on a proposal, a new line is staged into it instead, and
/// changing or removing a line, which a proposal can't hold, is refused.
/// </summary>
internal static class BudgetLinesEndpoints
{
    public static RouteGroupBuilder MapBudgetLinePages(this RouteGroupBuilder budgets)
    {
        budgets.MapGet("{year:int}/categories/{categoryId:guid}/lines/new", NewLine);
        budgets.MapPost("{year:int}/lines", AddLine);
        budgets.MapGet("{year:int}/lines/{lineId:guid}/edit", EditLine);
        budgets.MapPut("{year:int}/lines/{lineId:guid}", UpdateLine);
        budgets.MapDelete("{year:int}/lines/{lineId:guid}", RemoveLine);

        return budgets;
    }

    private static async Task<IResult> NewLine(
        int year,
        Guid categoryId,
        HttpContext context,
        [AsParameters] LinePageServices services,
        CancellationToken cancellationToken)
    {
        BudgetDto? budget = await services.Budgets.GetAsync(year, cancellationToken);
        if (budget is null)
        {
            return Gone(context, new BudgetNotFoundError(year));
        }

        BudgetLineChoices choices = await services.ChoicesAsync(budget, cancellationToken);
        if (!choices.HoldsLines(categoryId))
        {
            return Gone(context, new CategoryNotFoundError(new CategoryId(categoryId)));
        }

        Guid? me = UserSessionClaims.FindUserId(context.User)?.Value;
        Guid? payer = choices.Members.Any(member => member.Id == me) ? me : null;
        BudgetLineFormModel form = BudgetLineFormModel.ForNew(year, BudgetLineInput.Blank(categoryId, payer), choices, FormErrors.None);

        return Render.Fragment<BudgetLinePanel>(BudgetLinePanelModel.ForNew(form, NameOf(budget, categoryId)));
    }

    private static async Task<IResult> AddLine(
        int year,
        HttpContext context,
        [AsParameters] LinePageServices services,
        CancellationToken cancellationToken)
    {
        BudgetLineInput input = BudgetLineInput.From(await context.Request.ReadFormAsync(cancellationToken));
        (BudgetLineValues? values, FormErrors errors) = input.Validate(adding: true);
        BudgetWorkState work = await BudgetWork.StateAsync(context, year, services.Proposals, cancellationToken);
        if (work.Lost)
        {
            return BudgetWork.Lost(context);
        }

        ProposalDto? working = work.Proposal;

        if (values is not null && working is not null)
        {
            Result<ProposalChangeDto, BudgetError> staged = await services.WithBeneficiaryAsync(
                values,
                beneficiary => services.Proposals.StageAsync(
                    year,
                    working.Id,
                    new StageProposalChangeRequest(
                        ProposalChangeKind.NewLine,
                        Line: new AddLineRequest(values.CategoryId, values.Name, values.Direction, values.LineType, values.Payers, beneficiary, values.CanBeCut, PayslipId: values.PayslipId, PayslipKind: values.PayslipKind, RentalUnitId: values.RentalUnitId)),
                    cancellationToken),
                cancellationToken);
            if (staged.IsSuccess)
            {
                return Saved(context, $"Staged {values.Name} into {working.Name}.");
            }

            if (staged.Error is BudgetNotFoundError or ProposalNotFoundError)
            {
                return Gone(context, staged.Error);
            }

            errors = BudgetLineInput.ErrorsFor(staged.Error);
        }
        else if (values is not null)
        {
            Result<LineDto, BudgetError> added = await services.WithBeneficiaryAsync(
                values,
                beneficiary => services.Lines.AddLineAsync(
                    year,
                    new AddLineRequest(values.CategoryId, values.Name, values.Direction, values.LineType, values.Payers, beneficiary, values.CanBeCut, PayslipId: values.PayslipId, PayslipKind: values.PayslipKind, RentalUnitId: values.RentalUnitId),
                    cancellationToken),
                cancellationToken);
            if (added.IsSuccess)
            {
                return Saved(context, $"Added {added.Value.Name}.");
            }

            if (added.Error is BudgetNotFoundError)
            {
                return Gone(context, added.Error);
            }

            errors = BudgetLineInput.ErrorsFor(added.Error);
        }

        BudgetDto? budget = await services.Budgets.GetAsync(year, cancellationToken);
        if (budget is null)
        {
            return Gone(context, new BudgetNotFoundError(year));
        }

        BudgetLineChoices choices = await services.ChoicesAsync(budget, cancellationToken);
        return Render.Invalid<BudgetLineForm>(BudgetLineFormModel.ForNew(year, input, choices, errors));
    }

    // The panel for a line. A line that has gone since the page loaded can't open one: say so and reload the frame.
    private static async Task<IResult> EditLine(
        int year,
        Guid lineId,
        HttpContext context,
        [AsParameters] LinePageServices services,
        CancellationToken cancellationToken)
    {
        (BudgetDto? budget, LineDto? line) = await services.LineAsync(year, lineId, cancellationToken);
        if (budget is null || line is null)
        {
            return Gone(context, budget is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        BudgetLineChoices choices = await services.ChoicesAsync(budget, cancellationToken);
        await PrototypePercent.LoadAsync(context, year); // PROTOTYPE
        BudgetLineFormModel form = BudgetLineFormModel.ForEdit(year, line, BudgetLineInput.Of(line), choices, FormErrors.None)
            with { Percent = PrototypeLineFields.For(lineId) };

        return Render.Fragment<BudgetLinePanel>(BudgetLinePanelModel.ForEdit(year, line, form));
    }

    private static async Task<IResult> UpdateLine(
        int year,
        Guid lineId,
        HttpContext context,
        [AsParameters] LinePageServices services,
        CancellationToken cancellationToken)
    {
        IFormCollection raw = await context.Request.ReadFormAsync(cancellationToken);
        BudgetLineInput input = BudgetLineInput.From(raw);
        (BudgetDto? budget, LineDto? line) = await services.LineAsync(year, lineId, cancellationToken);
        if (budget is null || line is null)
        {
            return Gone(context, budget is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        (BudgetLineValues? values, FormErrors errors) = input.Validate(adding: false);

        // PROTOTYPE (variant B): the percentage is checked with the rest, and kept once the line is saved
        PrototypeSnapshot? proto = await PrototypePercent.LoadAsync(context, year);
        PrototypeFollow? follow = null;
        bool percentField = PrototypePercent.Variant == "B" && proto is not null && raw.ContainsKey("pctMode");
        if (percentField && raw["pctMode"] == "pct"
            && proto!.Problem(lineId, raw["pctRate"], raw["pctBase"], out follow) is { } problem)
        {
            errors = errors.Add("pctBase", problem);
            values = null;
        }
        BudgetWorkState work = await BudgetWork.StateAsync(context, year, services.Proposals, cancellationToken);
        if (work.Lost)
        {
            return BudgetWork.Lost(context);
        }

        ProposalDto? working = work.Proposal;
        if (values is not null && working is not null)
        {
            errors = FormErrors.None.AddForm(BudgetWork.CantHold("Changing a line", working));
        }
        else if (values is not null)
        {
            Result<LineDto, BudgetError> edited = await services.WithBeneficiaryAsync(
                values,
                beneficiary => services.Lines.EditLineAsync(
                    year,
                    lineId,
                    new EditLineRequest(values.CategoryId, values.Name, values.LineType, values.Payers, beneficiary, values.CanBeCut, values.PayslipId, values.PayslipKind),
                    cancellationToken),
                cancellationToken);
            if (edited.IsSuccess)
            {
                if (percentField && follow is not null)
                {
                    PrototypePercent.Set(lineId, follow);
                }
                else if (percentField)
                {
                    PrototypePercent.Clear(lineId);
                }

                return Saved(context, $"Saved {edited.Value.Name}.");
            }

            if (edited.Error is BudgetNotFoundError or LineNotFoundError)
            {
                return Gone(context, edited.Error);
            }

            errors = BudgetLineInput.ErrorsFor(edited.Error);
        }

        BudgetLineChoices choices = await services.ChoicesAsync(budget, cancellationToken);
        return Render.Invalid<BudgetLineForm>(BudgetLineFormModel.ForEdit(year, line, input, choices, errors)
            with { Percent = PrototypeLineFields.For(lineId, raw) });
    }

    private static async Task<IResult> RemoveLine(
        int year,
        Guid lineId,
        HttpContext context,
        [AsParameters] LinePageServices services,
        CancellationToken cancellationToken)
    {
        (BudgetDto? budget, LineDto? line) = await services.LineAsync(year, lineId, cancellationToken);
        if (budget is null || line is null)
        {
            return Gone(context, budget is null ? new BudgetNotFoundError(year) : new LineNotFoundError(new LineId(lineId)));
        }

        BudgetWorkState work = await BudgetWork.StateAsync(context, year, services.Proposals, cancellationToken);
        if (work.Lost)
        {
            return BudgetWork.Lost(context);
        }

        ProposalDto? working = work.Proposal;
        if (working is not null)
        {
            return Render.Invalid<BudgetLineRemoveForm>(
                BudgetLineRemoveFormModel.For(year, line.Id, line.Name) with { Error = BudgetWork.CantHold("Removing a line", working) });
        }

        // PROTOTYPE: a line others follow can't be removed until they stop
        if (await PrototypePercent.LoadAsync(context, year) is { } proto && proto.Followers(lineId) is [_, ..] followers)
        {
            string who = string.Join(", ", followers);
            return Render.Invalid<BudgetLineRemoveForm>(BudgetLineRemoveFormModel.For(year, line.Id, line.Name) with
            {
                Error = $"{who} {(followers.Count == 1 ? "follows" : "follow")} {line.Name}. Change or clear {(followers.Count == 1 ? "its" : "their")} percentage first."
            });
        }

        UnitResult<BudgetError> removed = await services.Lines.RemoveLineAsync(year, lineId, cancellationToken);
        if (removed.IsSuccess)
        {
            return Saved(context, $"Removed {line.Name}.");
        }

        if (removed.Error is BudgetNotFoundError or LineNotFoundError)
        {
            return Gone(context, removed.Error);
        }

        return Render.Invalid<BudgetLineRemoveForm>(BudgetLineRemoveFormModel.For(year, line.Id, line.Name) with { Error = removed.Error.Message });
    }

    private static string NameOf(BudgetDto budget, Guid categoryId) =>
        budget.Categories.Flatten().First(category => category.Id == categoryId).Name;
}

/// <summary>
/// The handlers the line panel calls, and what it reads with them. Bound with <c>[AsParameters]</c>, so each
/// constructor parameter matches a property.
/// </summary>
internal sealed class LinePageServices(
    [FromServices] BudgetHandlers budgets,
    [FromServices] BudgetLineHandlers lines,
    [FromServices] MemberHandlers members,
    [FromServices] BeneficiaryTagHandlers tags,
    [FromServices] BudgetProposalHandlers proposals,
    [FromServices] BudgetViewHandlers views,
    [FromServices] RentalUnitHandlers rentalUnits)
{
    public BudgetHandlers Budgets { get; } = budgets;

    public BudgetLineHandlers Lines { get; } = lines;

    public MemberHandlers Members { get; } = members;

    public BeneficiaryTagHandlers Tags { get; } = tags;

    public BudgetProposalHandlers Proposals { get; } = proposals;

    public BudgetViewHandlers Views { get; } = views;

    public RentalUnitHandlers RentalUnits { get; } = rentalUnits;

    /// <summary>The categories, members, tags and payslips a line's form offers.</summary>
    public async Task<BudgetLineChoices> ChoicesAsync(BudgetDto budget, CancellationToken cancellationToken) =>
        BudgetLineChoices.From(
            budget.Categories,
            await Members.ListAsync(cancellationToken),
            await Tags.ListAsync(cancellationToken),
            (await Views.GetHouseholdAsync(budget.Year, cancellationToken)).GetValueOrDefault()?.Payslips,
            await RentalUnits.ListAsync(cancellationToken));

    /// <summary>A year's budget and one of its lines; either is null when it doesn't exist.</summary>
    public async Task<(BudgetDto? Budget, LineDto? Line)> LineAsync(int year, Guid lineId, CancellationToken cancellationToken)
    {
        BudgetDto? budget = await Budgets.GetAsync(year, cancellationToken);
        LineDto? line = budget is null ? null : await Lines.GetLineAsync(year, lineId, cancellationToken);
        return (budget, line);
    }

    /// <summary>
    /// Saves a line with its beneficiary. A line for a new tag first makes the tag, or reuses the one already named
    /// that, ignoring case, since a tag is typed once and reused. The new tag is kept only if the line is saved.
    /// </summary>
    public async Task<Result<T, BudgetError>> WithBeneficiaryAsync<T>(
        BudgetLineValues values,
        Func<BeneficiaryDto, Task<Result<T, BudgetError>>> save,
        CancellationToken cancellationToken)
    {
        if (values.Beneficiary is { } beneficiary)
        {
            return await save(beneficiary);
        }

        BeneficiaryTagDto? existing = (await Tags.ListAsync(cancellationToken))
            .FirstOrDefault(tag => string.Equals(tag.Name, values.NewTag, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            return await save(new BeneficiaryDto(TagId: existing.Id));
        }

        // The tag and the line are saved together, so a refused line leaves no new tag behind
        return await Tags.CreateThenAsync(values.NewTag, tag => save(new BeneficiaryDto(TagId: tag.Id)), cancellationToken);
    }
}
