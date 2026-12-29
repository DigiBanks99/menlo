using CSharpFunctionalExtensions;
using Menlo.Api.Auth.Policies;
using Menlo.Api.Ui.Shared;
using Menlo.Application.GlobalVariables;
using Menlo.Lib.Budget;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.Enums;
using Menlo.Lib.GlobalVariables.Errors;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Settings;

/// <summary>
/// The Settings page. It belongs to no feature, so it works whichever features are switched off.
/// </summary>
internal static class SettingsEndpoints
{
    public static IEndpointRouteBuilder MapSettingsPages(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder settings = app.MapGroup("/settings");
        settings.MapGet("/", () => Results.LocalRedirect(SettingsSections.All[0].Href)).RequireAuthorization(MenloPolicies.CanViewBudget);

        RouteGroupBuilder variables = settings.MapGroup("/global-variables");
        variables.MapGet("/", Page).RequireAuthorization(MenloPolicies.CanViewBudget);
        variables.MapGet("/{kind}/new", Form).RequireAuthorization(MenloPolicies.CanEditBudget);
        variables.MapPost("/{kind}/values", Add).RequireAuthorization(MenloPolicies.CanEditBudget);

        return app;
    }

    private static async Task<IResult> Page(
        HttpContext context,
        [FromServices] IGlobalVariableContext variables,
        [FromServices] IAuthorizationService authorization,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        AuthorizationResult edit = await authorization.AuthorizeAsync(context.User, MenloPolicies.CanEditBudget);
        return Render.Page<GlobalVariablesPage>(context, await LoadAsync(variables, time, edit.Succeeded, cancellationToken));
    }

    private static IResult Form(string kind, [FromServices] TimeProvider time) =>
        GlobalVariablePresentation.Find(kind) is { } variable
            ? Render.Fragment<GlobalVariablePanel>(GlobalVariableFormModel.Empty(variable, BudgetCalendar.CurrentMonth(time.GetUtcNow())))
            : Results.NotFound();

    private static async Task<IResult> Add(
        HttpContext context,
        string kind,
        [FromForm(Name = GlobalVariableFormModel.PercentField)] string? percentText,
        [FromForm(Name = GlobalVariableFormModel.CountsFromField)] string? countsFromText,
        [FromServices] IGlobalVariables globalVariables,
        [FromServices] IGlobalVariableContext variables,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        if (GlobalVariablePresentation.Find(kind) is not { } variable)
        {
            return Results.NotFound();
        }

        GlobalVariableFormModel form = GlobalVariableFormModel.Typed(variable, percentText, countsFromText);
        (decimal percent, DateOnly countsFrom) = form.Read();

        Result<GlobalVariable, GlobalVariableError> value = GlobalVariablePresentation.Create(variable, percent);
        if (value.IsFailure)
        {
            // The first message for a field stays, so one that couldn't be read at all says that
            form.Errors.Add(GlobalVariableFormModel.PercentField, value.Error.Message);
        }

        if (!form.Errors.IsValid)
        {
            return Render.Invalid<GlobalVariableForm>(form);
        }

        Result<GlobalVariableValueId, GlobalVariableError> added = await globalVariables.AddAsync(value.Value, countsFrom, cancellationToken);
        if (added.IsFailure)
        {
            form.Errors.Add(GlobalVariableFormModel.CountsFromField, added.Error.Message);
            return Render.Invalid<GlobalVariableForm>(form);
        }

        new HxResponse()
            .Toast($"{form.Name} of {GlobalVariablePresentation.Text(value.Value)} saved, from {GlobalVariablePresentation.Date(countsFrom)}.")
            .ClosePanel()
            .SwapInto($"#{GlobalVariablesModel.Id}")
            .Apply(context.Response);
        return Render.Fragment<GlobalVariablesSection>(await LoadAsync(variables, time, canEdit: true, cancellationToken));
    }

    // A variable gets a few values a year, so the section reads them all
    private static async Task<GlobalVariablesModel> LoadAsync(
        IGlobalVariableContext variables,
        TimeProvider time,
        bool canEdit,
        CancellationToken cancellationToken) =>
        GlobalVariablesModel.For(
            await variables.GlobalVariableValues.AsNoTracking().ToListAsync(cancellationToken),
            BudgetCalendar.Today(time.GetUtcNow()),
            canEdit);
}
