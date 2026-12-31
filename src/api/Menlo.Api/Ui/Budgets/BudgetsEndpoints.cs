using CSharpFunctionalExtensions;
using Menlo.Api.Auth;
using Menlo.Api.Budget;
using Menlo.Api.Features;
using Menlo.Api.Receipts;
using Menlo.Api.Statements;
using Menlo.Api.Ui.Errors;
using Menlo.Api.Ui.Receipts;
using Menlo.Api.Ui.Shared;
using Menlo.Api.Ui.Statements;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Primitives;
using System.Globalization;
using static Menlo.Api.Ui.Budgets.BudgetResponses;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The budget page: one calendar year's budget, or the offer to create it. Like the JSON endpoints, it answers 404
/// while <c>Features:Budget</c> is off, and every signed-in member may use it.
/// </summary>
internal static class BudgetsEndpoints
{
    public static IEndpointRouteBuilder MapBudgetPage(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder budgets = app.MapGroup(BudgetQuery.Path).RequireBudgetFeature();

        budgets.MapGet(string.Empty, Page);
        budgets.MapPost(string.Empty, Create);
        budgets.MapGet("{year:int}/categories/new", NewCategory);
        budgets.MapPost("{year:int}/categories", AddCategory);
        budgets.MapGet("{year:int}/categories/{categoryId:guid}/edit", EditCategory);
        budgets.MapPut("{year:int}/categories/{categoryId:guid}", UpdateCategory);
        budgets.MapDelete("{year:int}/categories/{categoryId:guid}", RemoveCategory);
        budgets.MapGet("{year:int}/categories/{categoryId:guid}/commits/form", PlanForm);
        budgets.MapPost("{year:int}/categories/{categoryId:guid}/commits", CommitCategory);
        budgets.MapBudgetLinePages();
        budgets.MapBudgetAdjustPages();
        budgets.MapBudgetTriggerPages();
        budgets.MapBudgetPaymentPages();
        budgets.MapBudgetProposalPages();
        budgets.MapBudgetCopyPages();
        budgets.MapBudgetDeletePages();
        budgets.MapBudgetHomeLoanPages();
        budgets.MapBudgetRentalUnitPages();
        budgets.MapBudgetPayslipPages();
        budgets.MapBudgetPayPages();
        budgets.MapBudgetPackagePages();
        budgets.MapBudgetHourlyPages();
        budgets.MapBudgetTagPages();

        return app;
    }

    private static async Task<IResult> Page(
        HttpContext context,
        [FromServices] BudgetHandlers handlers,
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetTriggerHandlers triggerHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] BudgetAgentHandlers agentHandlers,
        [FromServices] ReceiptHandlers receiptHandlers,
        [FromServices] StatementHandlers statementHandlers,
        [FromServices] BudgetViewHandlers viewHandlers,
        [FromServices] BudgetLineHandlers lineHandlers,
        [FromServices] MemberHandlers memberHandlers,
        [FromServices] BeneficiaryTagHandlers tagHandlers,
        [FromServices] RentalUnitHandlers rentalUnitHandlers,
        [FromServices] RentalViewHandlers rentalViewHandlers,
        [FromServices] RentalTaxYearHandlers taxYearHandlers,
        [FromServices] BudgetPaymentsLoader paymentsLoader,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        BudgetQuery query = BudgetQuery.From(context.Request, currentMonth.Year);

        BudgetDto? budget = await handlers.GetAsync(query.Year, cancellationToken);
        // While proposals are switched on, or one is worked on, the grid previews them
        BudgetPageState state = budget is null
            ? new BudgetPageState(null, null, BudgetWorkState.Plan, [], [])
            : await BudgetWork.PageAsync(context, query.Year, planHandlers, proposalHandlers, cancellationToken);
        PlanDto? plan = state.Plan;
        ProposalDto? working = state.Work.Proposal;

        // The receipts are listed only while the Payments section is open to show them
        ReceiptListModel? receipts = query.Panel == BudgetRailSection.PaymentsKey
            ? ReceiptListModel.From(await receiptHandlers.ListAllAsync(cancellationToken))
            : null;

        // And the statements with rows to decide
        IReadOnlyList<StatementListItemModel>? statements = query.Panel == BudgetRailSection.PaymentsKey
            ? StatementListItemModel.WaitingFrom(await statementHandlers.ListAsync(cancellationToken), await memberHandlers.ListAsync(cancellationToken))
            : null;

        // Likewise the triggers, only while the Triggers section is open
        IReadOnlyList<TriggerDto>? triggers = budget is not null && query.Panel == BudgetRailSection.TriggersKey
            ? await triggerHandlers.ListAsync(query.Year, cancellationToken)
            : null;

        IReadOnlyList<FoldedTriggerDto>? foldedTriggers = triggers is not null
            ? await triggerHandlers.ListFoldedAsync(query.Year, cancellationToken)
            : null;

        // And the proposals, only while the Proposals section is open
        IReadOnlyList<ProposalDto>? proposals = budget is not null && query.Panel == BudgetRailSection.ProposalsKey
            ? await proposalHandlers.ListAsync(query.Year, cancellationToken)
            : null;

        // The agent's status, with the model probe, only while the Proposals section is open to show it
        AgentStatusDto? agent = proposals is null
            ? null
            : (await agentHandlers.StatusAsync(query.Year, cancellationToken)).GetValueOrDefault();

        // The views are read through the same handlers as the JSON endpoints: the household's fills the picker, and the
        // one the query chose gives the nets and lines the page shows
        // and they preview the proposals the grid does, once for every view; if they can't be previewed any more, the
        // views show the stored plan
        IReadOnlyList<Guid> previewed = state.Previewed;
        BudgetViewDto? household = null;
        if (budget is not null)
        {
            Result<BudgetViewDto, BudgetError> read = await viewHandlers.GetHouseholdAsync(query.Year, cancellationToken, previewed);
            if (read.IsFailure && previewed.Count > 0)
            {
                previewed = [];
                read = await viewHandlers.GetHouseholdAsync(query.Year, cancellationToken);
            }

            household = read.GetValueOrDefault();
        }

        // Each rental unit's view is read the same way, to list it in the picker with its rental profit
        List<RentalViewDto> rentalViews = [];
        if (household is not null)
        {
            foreach (RentalUnitDto unit in await rentalUnitHandlers.ListAsync(cancellationToken))
            {
                if ((await rentalViewHandlers.GetAsync(query.Year, unit.Id, cancellationToken, previewed)).TryGetValue(out RentalViewDto? rental))
                {
                    rentalViews.Add(rental);
                }
            }
        }

        BudgetViewDto? view = household is null || query.View is null
            ? null
            : query.View == BudgetViewPickerModel.Household
                ? household
                : query.RentalUnitView is { } rentalUnit
                    ? rentalViews.FirstOrDefault(rental => rental.RentalUnitId == rentalUnit) is { } selected ? RentalViewAsView.Of(selected) : null
                    : (await viewHandlers.GetMemberAsync(query.Year, Guid.Parse(query.View), cancellationToken, previewed)).GetValueOrDefault();

        // A view that can't be read, such as a rental unit that has gone, shows the whole plan, with its choice selected
        if (view is null && query.View is not null)
        {
            query = query with { View = null };
        }

        // The month's table is read through the same handler as the JSON endpoint, and only while the month is open.
        // It is the table of the view the query chose, or of the whole plan, and previews the proposals the grid does;
        // if they can't be previewed any more it shows the stored plan
        MonthTableDto? month = null;
        if (budget is not null && query.Month is { } openMonth)
        {
            Func<IReadOnlyList<Guid>, Task<Result<MonthTableDto, BudgetError>>> read = ids => query.View switch
            {
                null => planHandlers.GetMonthAsync(query.Year, openMonth, cancellationToken, ids),
                BudgetViewPickerModel.Household => viewHandlers.GetHouseholdMonthAsync(query.Year, openMonth, cancellationToken, ids),
                _ when query.RentalUnitView is { } unit => rentalViewHandlers.GetMonthAsync(query.Year, unit, openMonth, cancellationToken, ids),
                _ => viewHandlers.GetMemberMonthAsync(query.Year, Guid.Parse(query.View), openMonth, cancellationToken, ids)
            };

            Result<MonthTableDto, BudgetError> table = await read(query.View is null ? state.Previewed : previewed);
            if (table.IsFailure && (query.View is null ? state.Previewed : previewed).Count > 0)
            {
                table = await read([]);
            }

            month = table.GetValueOrDefault();
        }

        // The tax-year report is read through the same handler as the JSON endpoint, only while the switch is on
        RentalTaxYearDto? taxYear = null;
        if (view is not null && query.TaxYear && query.RentalUnitView is { } taxUnit)
        {
            taxYear = (await taxYearHandlers.GetAsync(taxUnit, query.Year, cancellationToken)).GetValueOrDefault();
        }

        // The "Who it is for" filter's choices are read only while its section is open or it is set, and who each line
        // is for only while it is set
        BudgetWhoChoices? who = budget is not null && (query.Panel == BudgetRailSection.WhoKey || query.Who is not null)
            ? new BudgetWhoChoices(await memberHandlers.ListAsync(cancellationToken), await tagHandlers.ListAsync(cancellationToken))
            : null;
        IReadOnlyDictionary<Guid, BeneficiaryDto>? beneficiaries = budget is not null && query.Who is not null
            ? await lineHandlers.BeneficiariesAsync(query.Year, cancellationToken)
            : null;

        // The rental units, only while the Year tools section is open to list them, or the Proposals section to name them
        IReadOnlyList<RentalUnitDto>? rentalUnits = budget is not null && query.Panel is BudgetRailSection.YearKey or BudgetRailSection.ProposalsKey
            ? await rentalUnitHandlers.ListAsync(cancellationToken)
            : null;

        // The members, only while the Proposals section is open to name who pays, or the Year tools to name payslip owners
        IReadOnlyList<MemberDto>? members = budget is not null && query.Panel is BudgetRailSection.ProposalsKey or BudgetRailSection.YearKey
            ? who?.Members ?? await memberHandlers.ListAsync(cancellationToken)
            : null;

        // The month of payments under a line, only while the query opens one and its line is in the grid
        BudgetPaymentsModel? payments = budget is not null && view is null && query.PayTarget is { } payTarget
            ? await paymentsLoader.LoadAsync(query, payTarget, plan, cancellationToken)
            : null;

        return Render.Page<BudgetPage>(
            context,
            BudgetPageModel.Create(query, budget is not null, currentMonth, budget?.Categories, receipts, ReceiptsNav.CountOf(context), plan, triggers, proposals, agent, working, state.On, state.FormPlan, month, household, view, rentalViews, who, beneficiaries, rentalUnits, taxYear, foldedTriggers, payments, members, UserSessionClaims.FindUserId(context.User)?.Value, statements));
    }

    private static async Task<IResult> Create(HttpContext context, [FromServices] BudgetHandlers handlers, CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        if (!int.TryParse(form["year"], NumberStyles.None, CultureInfo.InvariantCulture, out int year))
        {
            return new HxResponse().Toast("Choose a year for the budget.", MnlTone.Error).NoContent(context);
        }

        Result<BudgetDto, BudgetError> created = await handlers.CreateAsync(year, cancellationToken);
        string url = new BudgetQuery(year).Url();

        if (created.IsSuccess)
        {
            Flash.Set(context, $"The {year} budget is ready.");
            return Navigate.To(context, url);
        }

        // Someone else made it first: show them the year's budget
        if (created.Error is BudgetYearTakenError)
        {
            Flash.Set(context, created.Error.Message, MnlTone.Info);
            return Navigate.To(context, url);
        }

        return new HxResponse().Toast(created.Error.Message, MnlTone.Error).NoContent(context);
    }

    // The form again, empty, with a top-level category chosen as the parent: the "add a subcategory" buttons ask for it
    private static async Task<IResult> NewCategory(int year, Guid? parentId, [FromServices] BudgetHandlers handlers, CancellationToken cancellationToken)
    {
        BudgetDto? budget = await handlers.GetAsync(year, cancellationToken);
        if (budget is null)
        {
            return Results.NotFound();
        }

        BudgetCategoryFormModel form = BudgetCategoryFormModel.Blank(year, budget.Categories);
        string parent = budget.Categories.Any(category => category.Id == parentId) ? parentId.ToString()! : string.Empty;

        return Render.Fragment<BudgetCategoryForm>(form.With(string.Empty, parent, FormErrors.None));
    }

    private static async Task<IResult> AddCategory(int year, HttpContext context, [FromServices] BudgetHandlers handlers, CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        string name = form["name"].ToString();
        string parent = form["parentId"].ToString();

        (Guid? parentId, FormErrors errors) = ParseParent(parent);

        if (errors.IsValid)
        {
            Result<CategoryDto, BudgetError> added = await handlers.AddCategoryAsync(year, name, parentId, cancellationToken);
            if (added.IsSuccess)
            {
                return new HxResponse()
                    .Toast($"Added {added.Value.Name}.")
                    .Raise(UiEvents.BudgetChanged)
                    .NoContent(context);
            }

            errors = ErrorsFor(added.Error);
        }

        BudgetDto? budget = await handlers.GetAsync(year, cancellationToken);
        return Render.Invalid<BudgetCategoryForm>(
            BudgetCategoryFormModel.Blank(year, budget?.Categories ?? []).With(name, parent, errors));
    }

    // The row menu's panel. A category that has gone since the page loaded (or a year with no budget) can't open
    // one: say so and reload the frame, so the row disappears.
    private static async Task<IResult> EditCategory(
        int year,
        Guid categoryId,
        HttpContext context,
        [FromServices] BudgetHandlers handlers,
        CancellationToken cancellationToken)
    {
        BudgetDto? budget = await handlers.GetAsync(year, cancellationToken);
        BudgetCategoryPanelModel? panel = budget is null ? null : BudgetCategoryPanelModel.For(year, budget.Categories, categoryId);

        return panel is null
            ? Gone(context, budget is null ? new BudgetNotFoundError(year) : new CategoryNotFoundError(new CategoryId(categoryId)))
            : Render.Fragment<BudgetCategoryPanel>(panel);
    }

    private static async Task<IResult> UpdateCategory(
        int year,
        Guid categoryId,
        HttpContext context,
        [FromServices] BudgetHandlers handlers,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        string name = form["name"].ToString();
        string parent = form["parentId"].ToString();

        (Guid? parentId, FormErrors errors) = ParseParent(parent);
        if (errors.IsValid)
        {
            Result<CategoryDto, BudgetError> updated = await handlers.UpdateCategoryAsync(year, categoryId, name, move: true, parentId, cancellationToken);
            if (updated.IsSuccess)
            {
                return new HxResponse()
                    .Toast($"Saved {updated.Value.Name}.")
                    .ClosePanel()
                    .Raise(UiEvents.BudgetChanged)
                    .NoContent(context);
            }

            // The category itself has gone: there is nothing left to edit
            if (updated.Error is BudgetNotFoundError
                || updated.Error is CategoryNotFoundError { CategoryId.Value: var missing } && missing == categoryId)
            {
                return Gone(context, updated.Error);
            }

            errors = ErrorsFor(updated.Error);
        }

        BudgetDto? budget = await handlers.GetAsync(year, cancellationToken);
        return Render.Invalid<BudgetCategoryEditForm>(
            BudgetCategoryEditFormModel.For(year, budget?.Categories ?? [], categoryId).With(name, parent, errors));
    }

    private static async Task<IResult> RemoveCategory(
        int year,
        Guid categoryId,
        HttpContext context,
        [FromServices] BudgetHandlers handlers,
        CancellationToken cancellationToken)
    {
        BudgetDto? budget = await handlers.GetAsync(year, cancellationToken);
        BudgetCategoryPanelModel? panel = budget is null ? null : BudgetCategoryPanelModel.For(year, budget.Categories, categoryId);
        if (panel is null)
        {
            return Gone(context, budget is null ? new BudgetNotFoundError(year) : new CategoryNotFoundError(new CategoryId(categoryId)));
        }

        UnitResult<BudgetError> removed = await handlers.RemoveCategoryAsync(year, categoryId, cancellationToken);
        if (removed.IsSuccess)
        {
            return new HxResponse()
                .Toast($"Removed {panel.Title}.")
                .ClosePanel()
                .Raise(UiEvents.BudgetChanged)
                .NoContent(context);
        }

        if (removed.Error is BudgetNotFoundError or CategoryNotFoundError)
        {
            return Gone(context, removed.Error);
        }

        return Render.Invalid<BudgetCategoryRemoveForm>(panel.Remove with { Error = removed.Error.Message });
    }

    // The category's form again, for another month: each line shows what it plans in that month, unless something
    // else was typed for it, which stays
    private static async Task<IResult> PlanForm(
        int year,
        Guid categoryId,
        HttpContext context,
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        BudgetQuery query = BudgetQuery.From(year.ToString(CultureInfo.InvariantCulture), context.Request.Query["panel"], null, year, open: context.Request.Query["open"], fold: context.Request.Query["fold"]);
        (PlanDto? plan, _) = await BudgetWork.PlanAsync(context, year, planHandlers, proposalHandlers, cancellationToken);
        PlanCategoryDto? category = plan?.Categories.FirstOrDefault(c => c.Id == categoryId);
        if (category is null)
        {
            return Gone(context, plan is null ? new BudgetNotFoundError(year) : new CategoryNotFoundError(new CategoryId(categoryId)));
        }

        int? shown = MonthOf(context.Request.Query["shown"]);
        Dictionary<Guid, string> typed = [];
        foreach ((Guid lineId, string text) in AmountsOf(context.Request.Query["lineId"], context.Request.Query["amount"]))
        {
            PlanLineDto? line = category.Lines.FirstOrDefault(l => l.Id == lineId);
            bool unchanged = line is not null && shown is { } month
                && MoneyFormat.TryParse(text, out decimal amount) && amount == line.Months[month - 1];
            if (!unchanged)
            {
                typed[lineId] = text;
            }
        }

        return Render.Fragment<BudgetPlanForm>(
            BudgetPlanFormModel.For(query, category, currentMonth, MonthOf(context.Request.Query["fromMonth"]), typed));
    }

    // Saving a category's form commits every line's amount from the chosen month. Then the frame reloads with the next
    // category that isn't set up open, or with none. While the member works on a proposal, the lines whose amount
    // changed are staged into it instead, and the form stays open.
    private static async Task<IResult> CommitCategory(
        int year,
        Guid categoryId,
        HttpContext context,
        [FromServices] BudgetPlanHandlers planHandlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        BudgetQuery query = BudgetQuery.From(year.ToString(CultureInfo.InvariantCulture), form["panel"], null, year, open: form["open"], fold: form["fold"]);

        (PlanDto? plan, BudgetWorkState work) = await BudgetWork.PlanAsync(context, year, planHandlers, proposalHandlers, cancellationToken);
        if (work.Lost)
        {
            return LostFromFrame(context, query);
        }

        ProposalDto? working = work.Proposal;
        PlanCategoryDto? category = plan?.Categories.FirstOrDefault(c => c.Id == categoryId);
        if (category is null)
        {
            return GoneFromFrame(context, query, plan is null ? new BudgetNotFoundError(year) : new CategoryNotFoundError(new CategoryId(categoryId)));
        }

        int? fromMonth = MonthOf(form["fromMonth"]);
        FormErrors errors = FormErrors.None;
        if (fromMonth is not { } month || !BudgetPlanFormModel.OpenMonths(year, currentMonth).Contains(month))
        {
            errors = errors.Add("fromMonth", "Choose a month from this month to December.");
        }

        // Lines added to the category since the form opened aren't in it, and lines since removed are left out. A
        // calculated line has no input, so an amount posted for one (a stale form) is ignored
        Dictionary<Guid, string> typed = [];
        List<LineAmountDto> changes = [];
        foreach ((Guid lineId, string text) in AmountsOf(form["lineId"], form["amount"]))
        {
            if (category.Lines.All(line => line.Id != lineId || line.IsWorkedOut) || typed.ContainsKey(lineId))
            {
                continue;
            }

            typed[lineId] = text;
            if (!MoneyFormat.TryParse(text, out decimal amount))
            {
                errors = errors.Add(BudgetPlanFormModel.AmountKey(lineId), "Enter an amount in rand, such as 2 200.00. Enter 0 to end the line.");
            }
            else if (amount < 0)
            {
                errors = errors.Add(BudgetPlanFormModel.AmountKey(lineId), "An amount can't be below zero.");
            }
            else if (!Money.IsStorable(amount))
            {
                errors = errors.Add(BudgetPlanFormModel.AmountKey(lineId), "Enter an amount in rand and cents, such as 2 200.00, of no more than R9 999 999 999 999 999.99.");
            }
            else
            {
                changes.Add(new LineAmountDto(lineId, amount));
            }
        }

        if (errors.IsValid && changes.Count == 0)
        {
            errors = errors.AddForm($"{category.Name} has no lines to save.");
        }

        if (errors.IsValid && working is not null)
        {
            return await StageCategoryAsync(context, query, category, fromMonth!.Value, changes, working, typed, currentMonth, proposalHandlers, cancellationToken);
        }

        if (errors.IsValid)
        {
            Result<CommitDto, BudgetError> committed = await planHandlers.CommitAsync(year, new CommitRequest(fromMonth!.Value, changes), cancellationToken);
            if (committed.IsSuccess)
            {
                PlanDto? after = await planHandlers.GetAsync(year, cancellationToken);
                Guid? next = after is null ? null : BudgetPlanFormModel.NextToSetUp(after, categoryId);

                new HxResponse()
                    .Toast($"Saved {category.Name} from {BudgetPlanFormModel.MonthName(year, fromMonth.Value)}.")
                    .Apply(context.Response);
                return Navigate.To(context, (query with { Edit = next }).Url(), BudgetRegion.Selector);
            }

            if (committed.Error is BudgetNotFoundError)
            {
                return GoneFromFrame(context, query, committed.Error);
            }

            errors = committed.Error switch
            {
                InvalidMonthError or CommitMonthFrozenError => FormErrors.None.Add("fromMonth", committed.Error.Message),
                _ => FormErrors.None.AddForm(committed.Error.Message)
            };
        }

        return Render.Invalid<BudgetPlanForm>(BudgetPlanFormModel.For(query, category, currentMonth, fromMonth, typed, errors));
    }

    // Only the lines whose amount in the chosen month differs from what the proposal already shows are staged, as dated
    // changes, all at once or none. The frame reloads with the form still open, so more can be tried.
    private static async Task<IResult> StageCategoryAsync(
        HttpContext context,
        BudgetQuery query,
        PlanCategoryDto category,
        int fromMonth,
        IReadOnlyList<LineAmountDto> changes,
        ProposalDto working,
        Dictionary<Guid, string> typed,
        DateOnly currentMonth,
        BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        StageProposalChangeRequest[] staged =
        [
            .. changes
                .Where(change => category.Lines.First(line => line.Id == change.LineId).Months[fromMonth - 1] != change.Amount)
                .Select(change => new StageProposalChangeRequest(ProposalChangeKind.DatedChange, change.LineId, fromMonth, change.Amount))
        ];

        FormErrors errors;
        if (staged.Length == 0)
        {
            errors = FormErrors.None.AddForm($"No amount changed, so nothing was staged into {working.Name}.");
        }
        else
        {
            Result<IReadOnlyList<ProposalChangeDto>, BudgetError> result =
                await proposalHandlers.StageAllAsync(query.Year, working.Id, staged, cancellationToken);
            if (result.IsSuccess)
            {
                new HxResponse()
                    .Toast($"Staged {category.Name} from {BudgetPlanFormModel.MonthName(query.Year, fromMonth)} into {working.Name}.")
                    .Apply(context.Response);
                return Navigate.To(context, (query with { Edit = category.Id }).Url(), BudgetRegion.Selector);
            }

            if (result.Error is BudgetNotFoundError or ProposalNotFoundError)
            {
                BudgetWork.Stop(context, query.Year);
                return GoneFromFrame(context, query, result.Error);
            }

            errors = result.Error is InvalidMonthError
                ? FormErrors.None.Add("fromMonth", result.Error.Message)
                : FormErrors.None.AddForm(result.Error.Message);
        }

        return Render.Invalid<BudgetPlanForm>(BudgetPlanFormModel.For(query, category, currentMonth, fromMonth, typed, errors));
    }

    // The proposal being worked on has gone: nothing is saved, and the frame reloads without the banner
    private static IResult LostFromFrame(HttpContext context, BudgetQuery query)
    {
        new HxResponse().Toast(BudgetWork.LostMessage, MnlTone.Error).Apply(context.Response);
        return Navigate.To(context, query.Url(), BudgetRegion.Selector);
    }

    // The form's category or budget has gone: say why and reload the frame with no form open
    private static IResult GoneFromFrame(HttpContext context, BudgetQuery query, BudgetError error)
    {
        new HxResponse().Toast(error.Message, MnlTone.Error).Apply(context.Response);
        return Navigate.To(context, query.Url(), BudgetRegion.Selector);
    }

    private static int? MonthOf(string? value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int month) && month is >= 1 and <= 12
            ? month
            : null;

    // The form sends each line's ID and amount as two lists in the same order
    private static IEnumerable<(Guid LineId, string Text)> AmountsOf(StringValues lineIds, StringValues amounts)
    {
        for (int i = 0; i < lineIds.Count; i++)
        {
            if (Guid.TryParse(lineIds[i], out Guid lineId))
            {
                yield return (lineId, i < amounts.Count ? amounts[i] ?? string.Empty : string.Empty);
            }
        }
    }

    private static (Guid? ParentId, FormErrors Errors) ParseParent(string parent)
    {
        if (parent.Length == 0)
        {
            return (null, FormErrors.None);
        }

        return Guid.TryParse(parent, out Guid parsed)
            ? (parsed, FormErrors.None)
            : (null, FormErrors.None.Add("parentId", "Choose one of the budget's categories, or none."));
    }

    // A problem with the name or the parent shows by that field; anything else, such as a year with no budget, on the form
    private static FormErrors ErrorsFor(BudgetError error) => error switch
    {
        InvalidCategoryNameError or CategoryNameTakenError => FormErrors.None.Add("name", error.Message),
        CategoryTooDeepError or CategoryNotFoundError or CategoryHasChildrenError or CategoryOwnParentError
            or CategoryHasLinesError =>
            FormErrors.None.Add("parentId", error.Message),
        _ => FormErrors.None.AddForm(error.Message)
    };
}
