using CSharpFunctionalExtensions;
using Menlo.Api.Auth.Policies;
using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget.Errors;
using Menlo.Ui.Components;
using Microsoft.AspNetCore.Mvc;
using System.Globalization;
using static Menlo.Api.Ui.Budgets.BudgetResponses;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The package a payslip's cash and funds are worked out from, on the payslip's page. A proposal can't hold a package, so a
/// change is refused while the member works on one.
/// </summary>
internal static class BudgetPackageEndpoints
{
    public static RouteGroupBuilder MapBudgetPackagePages(this RouteGroupBuilder budgets)
    {
        RouteGroupBuilder payslip = budgets.MapGroup("{year:int}/payslips/{payslipId:guid}").RequireAuthorization(MenloPolicies.CanEditBudget);
        payslip.MapGet("package/edit", Form);
        payslip.MapPost("package", SetUp);
        payslip.MapGet("package/amounts/new", TypeForm);
        payslip.MapPost("package/amounts", Type);
        payslip.MapPost("package/amounts/{month:int}/remove", Remove);
        payslip.MapPost("pay/stop", Stop);

        return budgets;
    }

    private static async Task<IResult> Form(
        int year,
        Guid payslipId,
        HttpContext context,
        [FromServices] PayslipTaxHandlers handlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken,
        bool add = false)
    {
        Result<PayslipPayDto, BudgetError> pay = await handlers.GetAsync(year, payslipId, cancellationToken);
        if (pay.IsFailure)
        {
            return Gone(context, pay.Error);
        }

        BudgetPackageInput input = pay.Value.Package is { } package
            ? BudgetPackageInput.For(package, add)
            : BudgetPackageInput.Blank(pay.Value, BudgetPayEndpoints.StartMonth(year, null, time));

        return Render.Fragment<BudgetPackagePanel>(BudgetPackageFormModel.For(year, pay.Value, input, FormErrors.None));
    }

    private static async Task<IResult> SetUp(
        int year,
        Guid payslipId,
        HttpContext context,
        [FromServices] PayslipTaxHandlers taxHandlers,
        [FromServices] PayslipPackageHandlers handlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        BudgetPackageInput input = BudgetPackageInput.From(await context.Request.ReadFormAsync(cancellationToken));
        Result<PayslipPayDto, BudgetError> pay = await taxHandlers.GetAsync(year, payslipId, cancellationToken);
        if (pay.IsFailure)
        {
            return Gone(context, pay.Error);
        }

        BudgetWorkState work = await BudgetWork.StateAsync(context, year, proposalHandlers, cancellationToken);
        if (work.Lost)
        {
            return BudgetWork.Lost(context);
        }

        bool isNew = pay.Value.Package is null;
        (SetUpPackageRequest? request, FormErrors errors) = input.Validate(asksPackage: isNew);
        if (work.Proposal is { } working)
        {
            errors = errors.AddForm(BudgetWork.CantHold("Setting up a package", working));
        }
        else if (request is not null)
        {
            Result<Maybe<NetPayChangeDto>, BudgetError> set = await handlers.SetUpAsync(year, payslipId, request, cancellationToken);
            if (set.IsSuccess)
            {
                return Saved(
                    context,
                    $"{(isNew ? "Set up the package." : "Saved the funds and the cash.")} {BudgetPayModel.NetPayText(year, set.Value.GetValueOrDefault())}");
            }

            errors = BudgetPackageFormModel.ErrorsFor(set.Error);
        }

        return Render.Invalid<BudgetPackageForm>(BudgetPackageFormModel.For(year, pay.Value, input, errors));
    }

    private static async Task<IResult> TypeForm(
        int year,
        Guid payslipId,
        HttpContext context,
        [FromServices] PayslipTaxHandlers handlers,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken,
        string? month = null,
        string? package = null)
    {
        Result<PayslipPayDto, BudgetError> pay = await handlers.GetAsync(year, payslipId, cancellationToken);
        if (pay.IsFailure)
        {
            return Gone(context, pay.Error);
        }

        return pay.Value.Package is { } current
            ? Render.Fragment<BudgetTypePayPanel>(TypeModel(
                year,
                pay.Value,
                current,
                BudgetPayEndpoints.StartMonth(year, month, time).ToString(CultureInfo.InvariantCulture),
                package ?? string.Empty,
                FormErrors.None))
            : Gone(context, new PackageNotFoundError(new(payslipId)));
    }

    private static async Task<IResult> Type(
        int year,
        Guid payslipId,
        HttpContext context,
        [FromServices] PayslipTaxHandlers taxHandlers,
        [FromServices] PayslipPackageHandlers handlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken)
    {
        IFormCollection form = await context.Request.ReadFormAsync(cancellationToken);
        Result<PayslipPayDto, BudgetError> pay = await taxHandlers.GetAsync(year, payslipId, cancellationToken);
        if (pay.IsFailure)
        {
            return Gone(context, pay.Error);
        }

        if (pay.Value.Package is not { } current)
        {
            return Gone(context, new PackageNotFoundError(new(payslipId)));
        }

        BudgetWorkState work = await BudgetWork.StateAsync(context, year, proposalHandlers, cancellationToken);
        if (work.Lost)
        {
            return BudgetWork.Lost(context);
        }

        (string month, string amount) = (form["month"].ToString(), form["package"].ToString());
        FormErrors errors = FormErrors.None;
        TypedPackageDto? request = BudgetTypePayKind.Package.Read(month, amount, errors) is var (from, package) ? new TypedPackageDto(from, package) : null;
        if (work.Proposal is { } working)
        {
            errors = errors.AddForm(BudgetWork.CantHold("Typing a real package", working));
        }
        else if (request is not null)
        {
            Result<Maybe<NetPayChangeDto>, BudgetError> typed = await handlers.TypeAsync(year, payslipId, request, cancellationToken);
            if (typed.IsSuccess)
            {
                return Saved(
                    context,
                    $"Saved the package of {BudgetPayModel.KnownMonth(year, request.Month)}. {BudgetPayModel.NetPayText(year, typed.Value.GetValueOrDefault())}");
            }

            errors = typed.Error is InvalidPackageError { Part: PackagePart.Funds }
                ? FormErrors.None.Add("package", typed.Error.Message)
                : BudgetPackageFormModel.ErrorsFor(typed.Error);
        }

        return Render.Invalid<BudgetTypePayForm>(TypeModel(year, pay.Value, current, month, amount, errors));
    }

    private static BudgetTypePayFormModel TypeModel(int year, PayslipPayDto pay, PayslipPackageDto package, string month, string amount, FormErrors errors) =>
        BudgetTypePayFormModel.For(
            year,
            pay,
            BudgetTypePayKind.Package,
            $"{BudgetPackageFormModel.ActionUrl(year, pay.Payslip.Id)}/amounts",
            from => package.For(from)?.Amount,
            month,
            amount,
            errors);

    private static Task<IResult> Remove(
        int year,
        Guid payslipId,
        int month,
        HttpContext context,
        [FromServices] PayslipPackageHandlers handlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken) =>
        ChangeAsync(
            year,
            context,
            proposalHandlers,
            "Removing a package",
            $"Removed the package of {BudgetPayModel.KnownMonth(year, month)}.",
            () => handlers.RemoveAsync(year, payslipId, month, cancellationToken),
            cancellationToken);

    private static Task<IResult> Stop(
        int year,
        Guid payslipId,
        HttpContext context,
        [FromServices] PayslipPackageHandlers handlers,
        [FromServices] BudgetProposalHandlers proposalHandlers,
        CancellationToken cancellationToken) =>
        ChangeAsync(
            year,
            context,
            proposalHandlers,
            "Going back to typed amounts",
            "The payslip's lines keep what they plan, as typed amounts.",
            () => handlers.StopAsync(year, payslipId, cancellationToken),
            cancellationToken);

    /// <summary>Makes a change a button asks for, without a form.</summary>
    internal static async Task<IResult> ChangeAsync(
        int year,
        HttpContext context,
        BudgetProposalHandlers proposalHandlers,
        string action,
        string done,
        Func<Task<Result<Maybe<NetPayChangeDto>, BudgetError>>> change,
        CancellationToken cancellationToken)
    {
        BudgetWorkState work = await BudgetWork.StateAsync(context, year, proposalHandlers, cancellationToken);
        if (work.Lost)
        {
            return BudgetWork.Lost(context);
        }

        if (work.Proposal is { } working)
        {
            return new HxResponse().Toast(BudgetWork.CantHold(action, working), MnlTone.Error).NoContent(context);
        }

        Result<Maybe<NetPayChangeDto>, BudgetError> changed = await change();

        return changed.IsSuccess
            ? Saved(context, $"{done} {BudgetPayModel.NetPayText(year, changed.Value.GetValueOrDefault())}")
            : Gone(context, changed.Error);
    }
}
