using CSharpFunctionalExtensions;
using Menlo.Application.Auth;
using Menlo.Application.Budget;
using Menlo.Lib.Budget.Entities;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Budget.ValueObjects;
using Menlo.Lib.Common.Abstractions;
using Menlo.Lib.Common.ValueObjects;
using Menlo.Lib.Purchases;
using Microsoft.EntityFrameworkCore;
using BudgetAggregate = Menlo.Lib.Budget.Entities.Budget;

namespace Menlo.Api.Budget;

/// <summary>
/// What can be done with a budget's payments: record one, change, remove or sort one, record Nothing this month for a line, read a month of
/// payments on a line or a category, and work out what the payment form fills in. The JSON endpoints call these, and
/// so will the budget page. A payment on a line of the home loan plans the loan again in the same save.
/// </summary>
public sealed class PaymentHandlers(IBudgetContext context, IUserContext users, CurrentUser currentUser, IPurchases purchases, HomeLoanPlanner homeLoan)
{
    /// <summary>
    /// Records a payment on a year's budget.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="request">The payment.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>.</param>
    /// <returns>The new payment, or why it is refused: the year has no budget, the member hasn't signed in, or the payment
    /// breaks a rule of the domain.</returns>
    public async Task<Result<PaymentDto, Error>> RecordAsync(
        int year,
        RecordPaymentRequest request,
        CancellationToken cancellationToken,
        bool save = true)
    {
        Result<Payment, Error> recorded = await CreateAsync(year, request, cancellationToken);
        if (recorded.IsFailure)
        {
            return recorded.Error;
        }

        if (!request.SaveAnyway && await PossibleDuplicateAsync(recorded.Value, cancellationToken) is { } duplicate)
        {
            return duplicate;
        }

        context.Payments.Add(recorded.Value);
        BudgetAggregate budget = (await context.LoadBudgetAsync(year, cancellationToken))!;
        await homeLoan.AfterPaymentAsync(budget, LinesOf(recorded.Value), cancellationToken);
        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return ToDto(recorded.Value);
    }

    /// <summary>
    /// Says whether a payment could be recorded on a year's budget, without recording it. A possible duplicate is not
    /// looked for.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="request">The payment.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>Nothing when it could be, or why <see cref="RecordAsync"/> would refuse it.</returns>
    public async Task<UnitResult<Error>> CheckAsync(int year, RecordPaymentRequest request, CancellationToken cancellationToken)
    {
        Result<Payment, Error> created = await CreateAsync(year, request, cancellationToken);

        return created.IsFailure ? created.Error : UnitResult.Success<Error>();
    }

    private async Task<Result<Payment, Error>> CreateAsync(int year, RecordPaymentRequest request, CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        Result<UserId, Error> member = await MemberAsync(request.MemberId, cancellationToken);
        if (member.IsFailure)
        {
            return member.Error;
        }

        Result<NewPayment, PaymentError> given = ToNewPayment(
            request.Kind, request.Date, request.Amount, member.Value, request.Note, request.Splits);
        if (given.IsFailure)
        {
            return given.Error;
        }

        Result<Payment, PaymentError> recorded = Payment.Record(budget, given.Value);

        return recorded.IsFailure ? recorded.Error : recorded.Value;
    }

    /// <summary>
    /// Changes a payment. Every field can change; a date in another year moves it to that year's budget.
    /// </summary>
    /// <param name="year">The calendar year of the budget the payment is in now.</param>
    /// <param name="paymentId">The payment.</param>
    /// <param name="request">What the payment should be now.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The changed payment, or why it is refused: the year has no budget or payment, the new date's year has no
    /// budget, the member hasn't signed in, it breaks a rule of the domain, or it is a possible duplicate and the request
    /// doesn't say to save anyway.</returns>
    public async Task<Result<PaymentDto, Error>> ChangeAsync(
        int year,
        Guid paymentId,
        ChangePaymentRequest request,
        CancellationToken cancellationToken)
    {
        Result<(BudgetAggregate Budget, Payment Payment), Error> found = await FindAsync(year, paymentId, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        (BudgetAggregate budget, Payment payment) = found.Value;
        BudgetAggregate? target = request.Date.Year == year ? budget : await context.LoadBudgetAsync(request.Date.Year, cancellationToken);
        if (target is null)
        {
            return new PaymentYearHasNoBudgetError(request.Date.Year);
        }

        Result<UserId, Error> member = request.MemberId is null
            ? Result.Success<UserId, Error>(payment.MemberId)
            : await MemberAsync(request.MemberId, cancellationToken);
        if (member.IsFailure)
        {
            return member.Error;
        }

        Result<NewPayment, PaymentError> given = ToNewPayment(
            request.Kind, request.Date, request.Amount, member.Value, request.Note, request.Splits);
        if (given.IsFailure)
        {
            return given.Error;
        }

        bool dateOrAmountChanged = payment.Date != request.Date || payment.Amount.Amount != request.Amount;
        LineId?[] linesBefore = LinesOf(payment);
        UnitResult<PaymentError> changed = payment.Change(target, given.Value);
        if (changed.IsFailure)
        {
            return changed.Error;
        }

        // Nothing is stored on a possible duplicate: the changes only live on this request's tracked payment
        if (!request.SaveAnyway && dateOrAmountChanged && await PossibleDuplicateAsync(payment, cancellationToken) is { } duplicate)
        {
            return duplicate;
        }

        // The earlier year first, so that the later one starts from what it comes to
        foreach (BudgetAggregate changedBudget in new[] { budget, target }.Distinct().OrderBy(b => b.Year))
        {
            await homeLoan.AfterPaymentAsync(changedBudget, [.. linesBefore, .. LinesOf(payment)], cancellationToken);
        }

        await context.SaveChangesAsync(cancellationToken);

        return ToDto(payment);
    }

    /// <summary>
    /// Reads one payment of a year's budget.
    /// </summary>
    /// <param name="year">The calendar year of the budget the payment is in.</param>
    /// <param name="paymentId">The payment.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The payment, or why it can't be read: the year has no budget or payment.</returns>
    public async Task<Result<PaymentDto, Error>> GetAsync(int year, Guid paymentId, CancellationToken cancellationToken)
    {
        Result<(BudgetAggregate Budget, Payment Payment), Error> found = await FindAsync(year, paymentId, cancellationToken);

        return found.IsFailure ? found.Error : ToDto(found.Value.Payment);
    }

    /// <summary>
    /// Removes a payment, for good.
    /// </summary>
    /// <param name="year">The calendar year of the budget the payment is in.</param>
    /// <param name="paymentId">The payment.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>Nothing when it is removed, or why it isn't: the year has no budget or payment.</returns>
    public async Task<UnitResult<Error>> RemoveAsync(int year, Guid paymentId, CancellationToken cancellationToken)
    {
        Result<(BudgetAggregate Budget, Payment Payment), Error> found = await FindAsync(year, paymentId, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        found.Value.Payment.Remove();
        context.Payments.Remove(found.Value.Payment);
        await homeLoan.AfterPaymentAsync(found.Value.Budget, LinesOf(found.Value.Payment), cancellationToken);
        await context.SaveChangesAsync(cancellationToken);

        return UnitResult.Success<Error>();
    }

    /// <summary>
    /// Sorts an unsorted split of a payment onto a line in the category it is on.
    /// </summary>
    /// <param name="year">The calendar year of the budget the payment is in.</param>
    /// <param name="paymentId">The payment.</param>
    /// <param name="splitId">The unsorted split.</param>
    /// <param name="lineId">The line to put it on.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The payment, or why the split can't be sorted: the year has no budget or payment, the payment has no such
    /// split, it is already on a line, or the line doesn't suit it.</returns>
    public async Task<Result<PaymentDto, Error>> SortSplitAsync(
        int year,
        Guid paymentId,
        Guid splitId,
        Guid lineId,
        CancellationToken cancellationToken)
    {
        Result<(BudgetAggregate Budget, Payment Payment), Error> found = await FindAsync(year, paymentId, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error;
        }

        UnitResult<PaymentError> sorted = found.Value.Payment.SortSplit(found.Value.Budget, new PaymentSplitId(splitId), new LineId(lineId));
        if (sorted.IsFailure)
        {
            return sorted.Error;
        }

        await homeLoan.AfterPaymentAsync(found.Value.Budget, LinesOf(found.Value.Payment), cancellationToken);
        await context.SaveChangesAsync(cancellationToken);

        return ToDto(found.Value.Payment);
    }

    private static LineId?[] LinesOf(Payment payment) => [.. payment.Splits.Select(split => split.LineId)];

    // The year's budget and one of its payments, loaded to be changed
    private async Task<Result<(BudgetAggregate Budget, Payment Payment), Error>> FindAsync(
        int year,
        Guid paymentId,
        CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        PaymentId id = new(paymentId);
        Payment? payment = await context.Payments.FirstOrDefaultAsync(p => p.Id == id && p.BudgetId == budget.Id, cancellationToken);

        return payment is null ? new PaymentNotFoundError(id) : (budget, payment);
    }

    // Another payment of the same kind and amount on the same date, in the payment's budget. Nothing this month is no
    // payment of an amount, so it never matches.
    private async Task<PossibleDuplicatePaymentError?> PossibleDuplicateAsync(Payment payment, CancellationToken cancellationToken)
    {
        if (payment.IsNothingThisMonth)
        {
            return null;
        }

        List<Payment> sameDay = await context.Payments
            .AsNoTracking()
            .Where(other => other.BudgetId == payment.BudgetId
                            && other.Id != payment.Id
                            && other.Kind == payment.Kind
                            && other.Date == payment.Date)
            .ToListAsync(cancellationToken);

        Payment? match = sameDay
            .OrderBy(other => other.CreatedAt)
            .FirstOrDefault(other => other.Amount.Amount == payment.Amount.Amount);
        if (match is null)
        {
            return null;
        }

        LineId? line = match.Splits
            .Where(split => split.LineId is not null)
            .OrderByDescending(split => split.Amount.Amount)
            .Select(split => split.LineId)
            .FirstOrDefault();

        return new PossibleDuplicatePaymentError(match.Id, match.CreatedBy, match.Amount.Amount, match.Date, line);
    }

    private static Result<NewPayment, PaymentError> ToNewPayment(
        PaymentKind? kind,
        DateOnly date,
        decimal amount,
        UserId member,
        string? note,
        IReadOnlyList<PaymentSplitRequest>? splitRequests)
    {
        Result<Money, PaymentError> total = RandsOf(amount);
        if (total.IsFailure)
        {
            return total.Error;
        }

        List<NewPaymentSplit> splits = [];
        foreach (PaymentSplitRequest split in splitRequests ?? [])
        {
            Result<Money, PaymentError> splitAmount = RandsOf(split.Amount);
            if (splitAmount.IsFailure)
            {
                return splitAmount.Error;
            }

            splits.Add(new NewPaymentSplit(
                split.LineId is { } line ? new LineId(line) : null,
                split.CategoryId is { } category ? new CategoryId(category) : null,
                splitAmount.Value));
        }

        return new NewPayment(kind, date, total.Value, member, note, splits);
    }

    /// <summary>
    /// Records Nothing this month for a line: nothing was paid on it in the month, so its plan no longer stands in.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="lineId">The line.</param>
    /// <param name="month">The month, 1 to 12.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <param name="save">Whether to save now. A caller that saves once for a list of changes passes <see langword="false"/>.</param>
    /// <returns>The new payment, or why it is refused: the year has no budget, the month isn't one of the twelve, the line
    /// isn't in the budget or takes no payments, the signed-in member isn't known, or something is already recorded on the
    /// line that month.</returns>
    public async Task<Result<PaymentDto, Error>> RecordNothingThisMonthAsync(
        int year,
        Guid lineId,
        int month,
        CancellationToken cancellationToken,
        bool save = true)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        if (month is < 1 or > 12)
        {
            return new InvalidPaymentMonthError(month);
        }

        Result<UserId, Error> member = await MemberAsync(null, cancellationToken);
        if (member.IsFailure)
        {
            return member.Error;
        }

        LineId line = new(lineId);
        (DateOnly from, DateOnly to) = MonthRange(year, month);
        bool somethingRecorded = await context.Payments
            .AsNoTracking()
            .AnyAsync(
                payment => payment.BudgetId == budget.Id
                           && payment.Date >= from
                           && payment.Date < to
                           && payment.Splits.Any(split => split.LineId == line),
                cancellationToken);

        Result<Payment, PaymentError> recorded = Payment.RecordNothingThisMonth(budget, line, month, member.Value, somethingRecorded);
        if (recorded.IsFailure)
        {
            return recorded.Error;
        }

        context.Payments.Add(recorded.Value);
        await homeLoan.AfterPaymentAsync(budget, LinesOf(recorded.Value), cancellationToken);
        if (save)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        return ToDto(recorded.Value);
    }

    /// <summary>
    /// Reads the payments with a split on a line in a month, oldest first.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="lineId">The line.</param>
    /// <param name="month">The month, 1 to 12.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The payments, or why they can't be read: the year has no budget, the line isn't in it, or the month isn't
    /// one of the twelve.</returns>
    public async Task<Result<IReadOnlyList<MonthPaymentDto>, Error>> ListForLineAsync(
        int year,
        Guid lineId,
        int month,
        CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        if (month is < 1 or > 12)
        {
            return new InvalidPaymentMonthError(month);
        }

        LineId line = new(lineId);
        if (budget.Lines.All(l => l.Id != line))
        {
            return new PaymentLineNotFoundError(line);
        }

        return Result.Success<IReadOnlyList<MonthPaymentDto>, Error>(
            await ReadMonthAsync(budget, month, split => split.LineId == line, cancellationToken));
    }

    /// <summary>
    /// Reads the payments with a split on a category's lines, or unsorted on the category, in a month, oldest first.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="categoryId">The category.</param>
    /// <param name="month">The month, 1 to 12.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The payments, or why they can't be read: the year has no budget, the category isn't in it, or the month
    /// isn't one of the twelve.</returns>
    public async Task<Result<IReadOnlyList<MonthPaymentDto>, Error>> ListForCategoryAsync(
        int year,
        Guid categoryId,
        int month,
        CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        if (month is < 1 or > 12)
        {
            return new InvalidPaymentMonthError(month);
        }

        CategoryId category = new(categoryId);
        if (budget.FindCategory(category) is null)
        {
            return new PaymentCategoryNotFoundError(category);
        }

        List<LineId> lines = [.. budget.Lines.Where(l => l.CategoryId == category).Select(l => l.Id)];

        return Result.Success<IReadOnlyList<MonthPaymentDto>, Error>(
            await ReadMonthAsync(
                budget,
                month,
                split => split.CategoryId == category || (split.LineId != null && lines.Contains(split.LineId.Value)),
                cancellationToken));
    }

    /// <summary>
    /// Works out what the payment form fills in: the member, and the line matched from the note.
    /// </summary>
    /// <param name="year">The calendar year of the budget.</param>
    /// <param name="kind">The payment's kind, which the note match needs.</param>
    /// <param name="lines">The lines the payment's splits are on so far.</param>
    /// <param name="categories">The categories its unsorted splits are on so far.</param>
    /// <param name="note">The note typed so far.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The defaults, or why they can't be worked out: the year has no budget, or no member is signed in.</returns>
    public async Task<Result<PaymentDefaultsDto, Error>> DefaultsAsync(
        int year,
        PaymentKind? kind,
        IReadOnlyCollection<Guid> lines,
        IReadOnlyCollection<Guid> categories,
        string? note,
        CancellationToken cancellationToken)
    {
        BudgetAggregate? budget = await context.LoadBudgetAsync(year, cancellationToken);
        if (budget is null)
        {
            return new BudgetNotFoundError(year);
        }

        Result<UserId, Error> signedIn = await MemberAsync(null, cancellationToken);
        if (signedIn.IsFailure)
        {
            return signedIn.Error;
        }

        UserId member = MemberFor(budget, lines, categories) ?? signedIn.Value;
        (LineId Line, string Note)? matched = kind is { } k ? await MatchByNoteAsync(budget, k, note, cancellationToken) : null;

        return new PaymentDefaultsDto(member.Value, matched?.Line.Value, matched?.Note);
    }

    // The one member every line points to: an income line's beneficiary when that is a member, or an expense line with
    // one payer. Unsorted splits, shared lines and lines pointing to different members leave it to the signed-in member.
    private static UserId? MemberFor(BudgetAggregate budget, IReadOnlyCollection<Guid> lines, IReadOnlyCollection<Guid> categories)
    {
        if (categories.Count > 0 || lines.Count == 0)
        {
            return null;
        }

        HashSet<UserId?> members = [];
        foreach (Guid id in lines)
        {
            Line? line = budget.Lines.FirstOrDefault(l => l.Id.Value == id);
            members.Add(line is null ? null : MemberOf(line));
        }

        return members.Count == 1 ? members.Single() : null;
    }

    private static UserId? MemberOf(Line line)
    {
        if (line.Direction == LineDirection.Income)
        {
            return line.BeneficiaryKind == BeneficiaryKind.Member ? line.BeneficiaryMemberId : null;
        }

        return line.Payers.Count == 1 ? line.Payers[0].UserId : null;
    }

    // The line of the latest payment of the same kind with the same note (trimmed, ignoring case): its largest split
    // that is on a line. No note, or no match, is no line.
    private async Task<(LineId Line, string Note)?> MatchByNoteAsync(
        BudgetAggregate budget,
        PaymentKind kind,
        string? note,
        CancellationToken cancellationToken)
    {
        string? wanted = note?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(wanted))
        {
            return null;
        }

        List<Payment> candidates = await context.Payments
            .AsNoTracking()
            .Where(payment => payment.BudgetId == budget.Id && payment.Kind == kind && payment.Note != null && payment.Note.ToLower() == wanted)
            .ToListAsync(cancellationToken);

        foreach (Payment payment in candidates
                     .OrderByDescending(p => p.Date)
                     .ThenByDescending(p => p.CreatedAt))
        {
            PaymentSplit? largest = payment.Splits
                .Where(split => split.LineId is { } line && budget.Lines.Any(l => l.Id == line && l.TakesPayments))
                .OrderByDescending(split => split.Amount.Amount)
                .FirstOrDefault();
            if (largest is not null)
            {
                return (largest.LineId!.Value, payment.Note!);
            }
        }

        return null;
    }

    private async Task<IReadOnlyList<MonthPaymentDto>> ReadMonthAsync(
        BudgetAggregate budget,
        int month,
        Func<PaymentSplit, bool> onTarget,
        CancellationToken cancellationToken)
    {
        (DateOnly from, DateOnly to) = MonthRange(budget.Year, month);
        List<Payment> payments = await context.Payments
            .AsNoTracking()
            .Where(payment => payment.BudgetId == budget.Id && payment.Date >= from && payment.Date < to)
            .ToListAsync(cancellationToken);
        payments = [.. payments.Where(payment => payment.Splits.Any(onTarget))];
        IReadOnlyDictionary<PaymentId, ItemCount> items = await purchases.CountItemsAsync(
            [.. payments.Select(payment => payment.Id)], cancellationToken);

        return
        [
            .. payments
                .OrderBy(payment => payment.Date)
                .ThenBy(payment => payment.CreatedAt)
                .SelectMany(payment => payment.Splits.Where(onTarget).Select(split => new MonthPaymentDto(
                    payment.Id.Value,
                    payment.Date,
                    payment.Note,
                    payment.MemberId.Value,
                    payment.Kind,
                    split.LineId?.Value,
                    split.Amount.Amount,
                    payment.Amount.Amount,
                    split.IsUnsorted,
                    payment.IsNothingThisMonth,
                    split.Id.Value,
                    items.TryGetValue(payment.Id, out ItemCount? bought)
                        ? new PaymentPurchaseDto(bought.PurchaseId.Value, bought.Items, bought.Difference)
                        : null)))
        ];
    }

    private async Task<Result<UserId, Error>> MemberAsync(Guid? requested, CancellationToken cancellationToken)
    {
        Guid? id = requested ?? currentUser.Value?.UserId.Value;
        if (id is not { } given)
        {
            return new PaymentMemberNotAMemberError(Guid.Empty);
        }

        UserId member = new(given);
        bool signedIn = await users.Users.AsNoTracking().AnyAsync(user => user.Id == member, cancellationToken);

        return signedIn ? member : new PaymentMemberNotAMemberError(given);
    }

    private static Result<Money, PaymentError> RandsOf(decimal amount)
    {
        Result<Money, Error> money = Money.Create(amount, Payment.Currency);
        return money.IsSuccess ? money.Value : new InvalidPaymentAmountError();
    }

    private static (DateOnly From, DateOnly To) MonthRange(int year, int month)
    {
        DateOnly from = new(year, month, 1);
        return (from, from.AddMonths(1));
    }

    private static PaymentDto ToDto(Payment payment) => new(
        payment.Id.Value,
        payment.Kind,
        payment.Date,
        payment.Amount.Amount,
        payment.MemberId.Value,
        payment.Note,
        payment.IsNothingThisMonth,
        [.. payment.Splits.Select(split => new PaymentSplitDto(split.Id.Value, split.LineId?.Value, split.CategoryId?.Value, split.Amount.Amount))]);
}
