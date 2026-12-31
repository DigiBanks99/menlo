using CSharpFunctionalExtensions;
using Menlo.Application.Auth;
using Menlo.Application.Budget;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.ValueObjects;
using Microsoft.EntityFrameworkCore;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Budget;

/// <summary>
/// What can be done with a budget's lines. The JSON endpoints call these, and so will the budget page.
/// </summary>
public sealed class BudgetLineHandlers(IBudgetContext context, IUserContext users, ILineUsage lineUsage, TimeProvider time)
{
    /// <summary>
    /// Adds a line to a lowest-level category of a year's budget.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="request">The new line.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>
    /// and saves the context itself.</param>
    /// <returns>The new line, or why it can't be added: the year has no budget, the line is incomplete or its payers
    /// or beneficiary are wrong, its category isn't in the budget or has subcategories, or a payer, a member
    /// beneficiary or a tag doesn't exist.</returns>
    public async Task<Result<LineDto, BudgetError>> AddLineAsync(
        int year,
        AddLineRequest request,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        // A beneficiary and payers left out are for the budget to fill in: a payslip line takes its payslip's owner
        Beneficiary? beneficiary = null;
        if (request.Beneficiary is not null)
        {
            Result<Beneficiary, BudgetError> chosen = Choose(request.Beneficiary);
            if (chosen.IsFailure)
            {
                return chosen.Error;
            }

            beneficiary = chosen.Value;
        }

        List<Payer> payers = ToPayers(request.Payers);
        IReadOnlySet<UserId> members = await SignedInAsync(payers, beneficiary, cancellationToken);
        IReadOnlySet<BeneficiaryTagId> tags = await ExistingAsync(beneficiary, cancellationToken);

        Result<Line, BudgetError> added = budget.AddLine(
            new NewLine(
                new CategoryId(request.CategoryId),
                request.Name,
                request.Direction,
                request.LineType,
                payers,
                beneficiary,
                request.CanBeCut,
                request.RentalUnitId is { } unit ? new RentalUnitId(unit) : null,
                true,
                request.PayslipId is { } payslipId ? new PayslipId(payslipId) : null,
                request.PayslipKind,
                request.IsTaxed),
            members,
            tags,
            await ExistingUnitsAsync(request.RentalUnitId, cancellationToken));
        if (added.IsFailure)
        {
            return added.Error;
        }

        await context.CarryHomeLoanAsync(budget, BudgetCalendar.CurrentMonth(time.GetUtcNow()), cancellationToken);

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return ToDto(added.Value, budget);
    }

    /// <summary>
    /// Reads a line of a year's budget, with its payers and beneficiary.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="lineId">The line.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The line, or <see langword="null"/> when the year has no budget or the budget has no such line.</returns>
    public async Task<LineDto?> GetLineAsync(int year, Guid lineId, CancellationToken cancellationToken)
    {
        LineId id = new(lineId);
        Line? line = context.LoadedBudget(year)?.Lines.FirstOrDefault(l => l.Id == id)
            ?? await context.Budgets
                .AsNoTracking()
                .Where(b => b.Year == year)
                .SelectMany(b => b.Lines)
                .Where(l => l.Id == id)
                .SingleOrDefaultAsync(cancellationToken);

        return line is null ? null : ToDto(line, await BaseNamesAsync(year, line, cancellationToken));
    }

    /// <summary>
    /// Finds a line of a category by name, trimmed and ignoring case.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="categoryId">The category the line sits in.</param>
    /// <param name="name">The line's name.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The line, or <see langword="null"/> when the category has none by that name.</returns>
    public async Task<LineDto?> FindLineByNameAsync(int year, Guid categoryId, string? name, CancellationToken cancellationToken)
    {
        string wanted = (name ?? string.Empty).Trim();
        CategoryId category = new(categoryId);
        IEnumerable<Line> lines = context.LoadedBudget(year)?.Lines
            ?? await context.Budgets
                .AsNoTracking()
                .Where(b => b.Year == year)
                .SelectMany(b => b.Lines)
                .Where(l => l.CategoryId == category)
                .ToListAsync(cancellationToken);

        Line? found = lines.FirstOrDefault(l =>
            l.CategoryId == category && string.Equals(l.Name.Trim(), wanted, StringComparison.OrdinalIgnoreCase));

        return found is null ? null : ToDto(found, await BaseNamesAsync(year, found, cancellationToken));
    }

    /// <summary>
    /// Reads who each line of a year's budget is for.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>Each line's ID with its beneficiary; empty when the year has no budget.</returns>
    public async Task<IReadOnlyDictionary<Guid, BeneficiaryDto>> BeneficiariesAsync(int year, CancellationToken cancellationToken)
    {
        IEnumerable<Line> lines = context.LoadedBudget(year)?.Lines
            ?? await context.Budgets
                .AsNoTracking()
                .Where(b => b.Year == year)
                .SelectMany(b => b.Lines)
                .ToListAsync(cancellationToken);

        return lines.ToDictionary(line => line.Id.Value, line => ToDto(line, _ => string.Empty).Beneficiary);
    }

    /// <summary>
    /// Changes a line of a year's budget: its name, type, payers, beneficiary, can-be-cut flag, or the category it
    /// sits in. What the request leaves out stays as it is.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="lineId">The line to change.</param>
    /// <param name="request">What to change.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>
    /// and saves the context itself.</param>
    /// <returns>The changed line, or why it can't be changed: the year has no budget or the budget has no such line,
    /// the changes are wrong, the category isn't in the budget or has subcategories, or a payer, a member beneficiary
    /// or a tag doesn't exist.</returns>
    public async Task<Result<LineDto, BudgetError>> EditLineAsync(
        int year,
        Guid lineId,
        EditLineRequest request,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        Beneficiary? beneficiary = null;
        if (request.Beneficiary is not null)
        {
            Result<Beneficiary, BudgetError> chosen = Choose(request.Beneficiary);
            if (chosen.IsFailure)
            {
                return chosen.Error;
            }

            beneficiary = chosen.Value;
        }

        List<Payer>? payers = request.Payers is null ? null : ToPayers(request.Payers);
        IReadOnlySet<UserId> members = await SignedInAsync(payers ?? [], beneficiary, cancellationToken);
        IReadOnlySet<BeneficiaryTagId> tags = await ExistingAsync(beneficiary, cancellationToken);

        // Payments are stored outside the budget, so ask only when the line is being put in a payslip
        bool hasPayments = request.PayslipId is not null
            && (await lineUsage.OfAsync(new LineId(lineId), cancellationToken)).HasPayments;

        Result<PercentageChange?, BudgetError> percentage = PercentageValue.ChangeFor(request.Percentage);
        if (percentage.IsFailure)
        {
            return percentage.Error;
        }

        Result<Line, BudgetError> edited = budget.EditLine(
            new LineId(lineId),
            new LineChanges(
                request.CategoryId is { } category ? new CategoryId(category) : null,
                request.Name,
                request.LineType,
                payers,
                beneficiary,
                request.CanBeCut,
                request.PayslipId is { } payslip ? new PayslipId(payslip) : null,
                request.PayslipKind,
                percentage.Value,
                request.IsTaxed),
            members,
            tags,
            hasPayments,
            BudgetCalendar.CurrentMonth(time.GetUtcNow()));
        if (edited.IsFailure)
        {
            return edited.Error;
        }

        await context.CarryHomeLoanAsync(budget, BudgetCalendar.CurrentMonth(time.GetUtcNow()), cancellationToken);

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return ToDto(edited.Value, budget);
    }

    /// <summary>
    /// Reads what the budget page's percentage form shows for a line: what the line can follow, and what a draft
    /// percentage would plan in the first month that can still change. Nothing is changed.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="lineId">The line.</param>
    /// <param name="draft">The percentage typed so far, or <see langword="null"/> when there is none.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="proposalId">The proposal the member works on, whose changes and new lines are read on top of the plan, or
    /// <see langword="null"/> for the plan alone.</param>
    /// <returns>The form's choices and preview, or why it can't be read: the year has no budget or the budget has no
    /// such line.</returns>
    public async Task<Result<PercentageFormDto, BudgetError>> PercentageFormAsync(
        int year,
        Guid lineId,
        PercentageValue? draft,
        CancellationToken cancellationToken,
        Guid? proposalId = null)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        LineId id = new(lineId);
        Proposal? proposal = proposalId is { } working ? budget.Proposals.FirstOrDefault(p => p.Id == new ProposalId(working)) : null;
        List<(LineId Id, string Name, CategoryId CategoryId)> lines =
        [
            .. budget.Lines.Select(l => (l.Id, l.Name, l.CategoryId)),
            .. (proposal?.Changes ?? []).Where(c => c.Kind == ProposalChangeKind.NewLine)
                .Select(c => (c.NewLineId!.Value, c.LineName!, c.CategoryId!.Value))
        ];
        if (!lines.Exists(l => l.Id == id))
        {
            return new LineNotFoundError(id);
        }

        bool CanFollow(PercentageBase @base) =>
            proposal is null ? budget.CanFollow(id, @base) : budget.CanFollowIn(proposal.Id, id, @base);

        string PathOf(Category category)
        {
            Category? parent = category.ParentId is { } parentId ? budget.Categories.FirstOrDefault(c => c.Id == parentId) : null;
            return parent is null ? category.Name : $"{parent.Name} > {category.Name}";
        }

        List<PercentageChoiceDto> choices =
        [
            .. budget.Payslips
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .Where(p => CanFollow(PercentageBase.OfPayslip(p.Id)))
                .Select(p => new PercentageChoiceDto(null, p.Id.Value, $"{p.Name} gross")),
            .. lines
                .Where(l => l.Id != id && CanFollow(PercentageBase.OfLine(l.Id)))
                .Select(l => (Line: l, Path: PathOf(budget.Categories.First(c => c.Id == l.CategoryId))))
                .OrderBy(x => x.Path, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.Line.Name, StringComparer.OrdinalIgnoreCase)
                .Select(x => new PercentageChoiceDto(x.Line.Id.Value, null, $"{x.Path} > {x.Line.Name}"))
        ];

        PercentagePreviewDto? preview = null;
        DateOnly currentMonth = BudgetCalendar.CurrentMonth(time.GetUtcNow());
        int firstOpen = Enumerable.Range(1, PlanCalculator.MonthsInYear)
            .FirstOrDefault(month => BudgetCalendar.StateOf(year, month, currentMonth) != BudgetMonthState.Frozen);
        if (draft is { Clears: false } && firstOpen > 0 && PercentageValue.ChangeFor(draft) is { IsSuccess: true, Value: { Value: { } percentage } })
        {
            Result<Money, BudgetError> amount = proposal is null
                ? budget.PreviewPercentage(id, percentage, firstOpen)
                : budget.PreviewPercentageIn(proposal.Id, id, percentage, firstOpen, currentMonth);
            if (amount.IsSuccess)
            {
                preview = new PercentagePreviewDto(firstOpen, amount.Value.Amount, BaseNames(budget)(percentage.Base));
            }
        }

        return new PercentageFormDto(choices, preview);
    }

    /// <summary>
    /// Removes a line from a year's budget, unless it has payments or an amount planned in a frozen month.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="lineId">The line to remove.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>
    /// and saves the context itself.</param>
    /// <returns>Nothing when the line is removed, or why it can't be: the year has no budget, the budget has no such
    /// line, or the line is in use.</returns>
    public async Task<UnitResult<BudgetError>> RemoveLineAsync(int year, Guid lineId, CancellationToken cancellationToken, bool save = true)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        LineId id = new(lineId);
        LineUsage usage = await lineUsage.OfAsync(id, cancellationToken);
        UnitResult<BudgetError> removed = budget.RemoveLine(id, usage.HasPaymentsToKeep, usage.HasFrozenPlannedAmount, BudgetCalendar.CurrentMonth(time.GetUtcNow()));
        if (removed.IsFailure)
        {
            return removed;
        }

        // What is left on the line is Nothing this month, which goes with it
        if (usage.HasPayments)
        {
            List<Payment> nothing = await context.Payments
                .Where(payment => payment.BudgetId == budget.Id && payment.Splits.Any(split => split.LineId == id))
                .ToListAsync(cancellationToken);
            foreach (Payment payment in nothing)
            {
                payment.Remove();
                context.Payments.Remove(payment);
            }
        }

        await context.CarryHomeLoanAsync(budget, BudgetCalendar.CurrentMonth(time.GetUtcNow()), cancellationToken);

        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return removed;
    }

    internal static Result<Beneficiary, BudgetError> Choose(BeneficiaryDto? chosen) => chosen is null
        ? new InvalidBeneficiaryError()
        : Beneficiary.Choose(
            chosen.MemberId is { } member ? new UserId(member) : null,
            chosen.TagId is { } tag ? new BeneficiaryTagId(tag) : null,
            chosen.Household);

    internal static List<Payer> ToPayers(IReadOnlyList<PayerDto>? payers) =>
        (payers ?? []).Select(p => new Payer(new UserId(p.UserId), p.Percent)).ToList();

    // The members among those a line names: its payers and a member beneficiary
    internal async Task<IReadOnlySet<UserId>> SignedInAsync(
        IEnumerable<Payer> payers,
        Beneficiary? beneficiary,
        CancellationToken cancellationToken)
    {
        List<UserId> named = payers.Select(payer => payer.UserId).ToList();
        if (beneficiary?.MemberId is { } member)
        {
            named.Add(member);
        }

        return (await users.Users
                .AsNoTracking()
                .Where(user => named.Contains(user.Id))
                .Select(user => user.Id)
                .ToListAsync(cancellationToken))
            .ToHashSet();
    }

    internal async Task<IReadOnlySet<BeneficiaryTagId>> ExistingAsync(
        Beneficiary? beneficiary,
        CancellationToken cancellationToken)
    {
        if (beneficiary?.TagId is not { } tagId)
        {
            return new HashSet<BeneficiaryTagId>();
        }

        return await context.BeneficiaryTags.AsNoTracking().AnyAsync(tag => tag.Id == tagId, cancellationToken)
            ? new HashSet<BeneficiaryTagId> { tagId }
            : new HashSet<BeneficiaryTagId>();
    }

    internal async Task<IReadOnlySet<RentalUnitId>> ExistingUnitsAsync(
        Guid? rentalUnitId,
        CancellationToken cancellationToken)
    {
        if (rentalUnitId is not { } id)
        {
            return new HashSet<RentalUnitId>();
        }

        RentalUnitId unitId = new(id);

        return await context.RentalUnits.AsNoTracking().AnyAsync(unit => unit.Id == unitId, cancellationToken)
            ? new HashSet<RentalUnitId> { unitId }
            : new HashSet<RentalUnitId>();
    }

    // What a line's percentage names as its base: a line's name, or "<payslip> gross"
    // The base of a percentage in a proposal can be a new line of the proposal
    internal static Func<PercentageBase, string> BaseNames(BudgetAggregate budget) =>
        @base => @base.LineId is { } lineId
            ? budget.Lines.FirstOrDefault(l => l.Id == lineId)?.Name
                ?? budget.Proposals.SelectMany(p => p.Changes).FirstOrDefault(c => c.NewLineId == lineId)?.LineName
                ?? string.Empty
            : $"{budget.Payslips.FirstOrDefault(p => p.Id == @base.PayslipId)?.Name} gross";

    // The names of a line's base, looked up when the budget isn't at hand
    private async Task<Func<PercentageBase, string>> BaseNamesAsync(int year, Line line, CancellationToken cancellationToken)
    {
        if (line.Percentage is not { } percentage)
        {
            return _ => string.Empty;
        }

        if (context.LoadedBudget(year) is { } loaded)
        {
            return BaseNames(loaded);
        }

        string? name = percentage.Base.LineId is { } baseLine
            ? await context.Budgets.AsNoTracking().Where(b => b.Year == year).SelectMany(b => b.Lines)
                .Where(l => l.Id == baseLine).Select(l => l.Name).FirstOrDefaultAsync(cancellationToken)
            : await context.Budgets.AsNoTracking().Where(b => b.Year == year).SelectMany(b => b.Payslips)
                .Where(p => p.Id == percentage.Base.PayslipId).Select(p => p.Name).FirstOrDefaultAsync(cancellationToken);

        return @base => @base.LineId is null ? $"{name} gross" : name ?? string.Empty;
    }

    internal static LineDto ToDto(Line line, BudgetAggregate budget) => ToDto(line, BaseNames(budget));

    internal static PercentageDto? ToDto(Percentage? percentage, Func<PercentageBase, string> baseName) => percentage is null
        ? null
        : new PercentageDto(percentage.Rate, percentage.Base.LineId?.Value, percentage.Base.PayslipId?.Value, baseName(percentage.Base));

    internal static LineDto ToDto(Line line, Func<PercentageBase, string> baseName) => new(
        line.Id.Value,
        line.CategoryId.Value,
        line.Name,
        line.Direction,
        line.LineType,
        line.Payers.Select(payer => new PayerDto(payer.UserId.Value, payer.Percent)).ToList(),
        new BeneficiaryDto(line.Beneficiary.MemberId?.Value, line.Beneficiary.TagId?.Value, line.Beneficiary.Kind == BeneficiaryKind.Household),
        line.CanBeCut,
        line.RentalUnitId?.Value,
        line.PayslipId?.Value,
        line.PayslipKind,
        line.TakesPayments,
        [.. line.RentalShares
            .OrderBy(share => share.FromMonth)
            .ThenBy(share => share.RentalUnitId.Value)
            .Select(share => new LineRentalShareDto(share.RentalUnitId.Value, share.FromMonth, share.Percent))],
        [.. line.PayerChanges
            .GroupBy(change => change.FromMonth)
            .OrderBy(month => month.Key)
            .Select(month => new LinePayersDto(
                month.Key,
                [.. month.OrderBy(change => change.UserId.Value).Select(change => new PayerDto(change.UserId.Value, change.Percent))]))],
        [.. line.TriggeredPayerChanges.Select(change => BudgetPlanHandlers.ToDto(change, line.Id))],
        [.. line.TriggeredRentalShares.OrderBy(share => share.Sequence).Select(share => BudgetPlanHandlers.ToDto(share, line.Id))],
        ToDto(line.Percentage, baseName),
        line.IsTaxed);
}
