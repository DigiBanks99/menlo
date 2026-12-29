using CSharpFunctionalExtensions;
using Menlo.Api.Auth.Policies;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget;
using Menlo.Lib.GlobalVariables;
using Menlo.Lib.GlobalVariables.Enums;
using Menlo.Lib.GlobalVariables.Errors;
using Menlo.Lib.GlobalVariables.ValueObjects;
using Menlo.Ui.Components;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Settings;

/// <summary>
/// The Settings page. It belongs to no feature, so it works whichever features are switched off.
/// </summary>
internal static class SettingsEndpoints
{
    public static IHostApplicationBuilder AddSettingsUi(this IHostApplicationBuilder builder)
    {
        builder.Services.AddScoped<GlobalVariablesUi>();
        return builder;
    }

    public static IEndpointRouteBuilder MapSettingsPages(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder settings = app.MapGroup("/settings");
        settings.MapGet("/", () => Results.LocalRedirect(SettingsSections.All[0].Href)).RequireAuthorization(MenloPolicies.CanViewBudget);

        RouteGroupBuilder variables = settings.MapGroup("/global-variables");
        variables.MapGet("/", Page).RequireAuthorization(MenloPolicies.CanViewBudget);
        variables.MapGet("/{kind}/new", AddForm).RequireAuthorization(MenloPolicies.CanEditBudget);
        variables.MapPost("/{kind}/values", Add).RequireAuthorization(MenloPolicies.CanEditBudget);
        variables.MapGet("/values/{id:guid}/edit", EditForm).RequireAuthorization(MenloPolicies.CanEditBudget);
        variables.MapPost("/values/{id:guid}", Correct).RequireAuthorization(MenloPolicies.CanEditBudget);
        variables.MapPost("/values/{id:guid}/remove", Remove).RequireAuthorization(MenloPolicies.CanEditBudget);

        return app;
    }

    private static async Task<IResult> Page(
        HttpContext context,
        [FromServices] GlobalVariablesUi variables,
        [FromServices] IAuthorizationService authorization,
        CancellationToken cancellationToken,
        string? history = null)
    {
        AuthorizationResult edit = await authorization.AuthorizeAsync(context.User, MenloPolicies.CanEditBudget);
        return Render.Page<GlobalVariablesPage>(
            context,
            await variables.SectionAsync(GlobalVariablePresentation.Find(history), edit.Succeeded, focus: null, cancellationToken));
    }

    private static IResult AddForm(string kind, [FromServices] TimeProvider time) =>
        GlobalVariablePresentation.Find(kind) is { } variable
            ? Render.Fragment<GlobalVariablePanel>(GlobalVariableFormModel.Empty(variable, BudgetCalendar.CurrentMonth(time.GetUtcNow())))
            : Results.NotFound();

    private static async Task<IResult> Add(
        HttpContext context,
        string kind,
        [FromForm(Name = GlobalVariableFormModel.PercentField)] string? percent,
        [FromForm(Name = GlobalVariableFormModel.CountsFromField)] string? countsFrom,
        [FromServices] IGlobalVariables globalVariables,
        [FromServices] GlobalVariablesUi variables,
        CancellationToken cancellationToken)
    {
        if (GlobalVariablePresentation.Find(kind) is not { } variable)
        {
            return Results.NotFound();
        }

        GlobalVariableFormModel form = GlobalVariableFormModel.Typed(variable, percent, countsFrom);
        if (Read(form, variable) is not var (value, date))
        {
            return Render.Invalid<GlobalVariableForm>(form);
        }

        Result<GlobalVariableValueId, GlobalVariableError> added = await globalVariables.AddAsync(value, date, cancellationToken);
        if (added.IsFailure)
        {
            form.Errors.Add(GlobalVariableFormModel.CountsFromField, added.Error.Message);
            return Render.Invalid<GlobalVariableForm>(form);
        }

        return Changed(
            context,
            $"{form.Name} of {GlobalVariablePresentation.Text(value)} saved, from {GlobalVariablePresentation.Date(date)}.",
            await variables.SectionAsync(OpenHistory(context.Request), canEdit: true, focus: null, cancellationToken));
    }

    // The panel, or with remove the question that takes the form's place in it
    private static async Task<IResult> EditForm(
        HttpContext context,
        Guid id,
        [FromServices] GlobalVariablesUi variables,
        CancellationToken cancellationToken,
        bool remove = false)
    {
        if (await variables.FindAsync(new GlobalVariableValueId(id), cancellationToken) is not var (entry, history))
        {
            return Gone(context);
        }

        return remove
            ? Render.Fragment<GlobalVariableRemove>(GlobalVariableRemoveModel.For(entry, history))
            : Render.Fragment<GlobalVariablePanel>(GlobalVariableFormModel.Edit(entry));
    }

    private static async Task<IResult> Correct(
        HttpContext context,
        Guid id,
        [FromForm(Name = GlobalVariableFormModel.VersionField)] uint? version,
        [FromForm(Name = GlobalVariableFormModel.PercentField)] string? percent,
        [FromForm(Name = GlobalVariableFormModel.CountsFromField)] string? countsFrom,
        [FromServices] IGlobalVariables globalVariables,
        [FromServices] GlobalVariablesUi variables,
        CancellationToken cancellationToken)
    {
        GlobalVariableValueId valueId = new(id);
        if (await variables.FindAsync(valueId, cancellationToken) is not var (entry, _))
        {
            return Gone(context);
        }

        GlobalVariableKind kind = entry.Value.Kind;
        GlobalVariableFormModel form = GlobalVariableFormModel.EditTyped(entry, version ?? 0, percent, countsFrom);
        if (Read(form, kind) is not var (value, date))
        {
            return Render.Invalid<GlobalVariableForm>(form);
        }

        UnitResult<GlobalVariableError> corrected = await globalVariables.CorrectAsync(valueId, version ?? 0, value, date, cancellationToken);
        if (corrected.IsFailure)
        {
            return corrected.Error switch
            {
                ValueNotFoundError => Gone(context),
                ValueChangedError changed => await ChangedByAnotherAsync(changed),
                _ => Render.Invalid<GlobalVariableForm>(WithError(form, GlobalVariableFormModel.CountsFromField, corrected.Error))
            };
        }

        return Changed(
            context,
            $"{form.Name} corrected: {GlobalVariablePresentation.Text(value)} from {GlobalVariablePresentation.Date(date)}.",
            await variables.SectionAsync(kind, canEdit: true, focus: null, cancellationToken));

        // The form starts again from what the other person saved
        async Task<IResult> ChangedByAnotherAsync(ValueChangedError changed)
        {
            if (await variables.FindAsync(valueId, cancellationToken) is not var (latest, _))
            {
                return Gone(context);
            }

            GlobalVariableFormModel again = GlobalVariableFormModel.Edit(latest);
            again.Errors.AddForm($"{changed.Message} This is the value now.");
            return Render.Invalid<GlobalVariableForm>(again);
        }
    }

    private static async Task<IResult> Remove(
        HttpContext context,
        Guid id,
        [FromForm(Name = GlobalVariableFormModel.VersionField)] uint? version,
        [FromServices] IGlobalVariables globalVariables,
        [FromServices] GlobalVariablesUi variables,
        CancellationToken cancellationToken)
    {
        GlobalVariableValueId valueId = new(id);
        if (await variables.FindAsync(valueId, cancellationToken) is not var (entry, history))
        {
            return Gone(context);
        }

        UnitResult<GlobalVariableError> removed = await globalVariables.RemoveAsync(valueId, version ?? 0, cancellationToken);
        if (removed.IsFailure)
        {
            return removed.Error is ValueNotFoundError
                ? Gone(context)
                : Render.Invalid<GlobalVariableRemove>(GlobalVariableRemoveModel.For(entry, history, $"{removed.Error.Message} This is the value now."));
        }

        GlobalVariableKind kind = entry.Value.Kind;
        return Changed(
            context,
            $"{GlobalVariablePresentation.Name(kind)} of {GlobalVariablePresentation.Text(entry.Value)} removed.",
            await variables.SectionAsync(kind, canEdit: true, focus: kind, cancellationToken));
    }

    // What was typed, or null with what is wrong with it on the form
    private static (GlobalVariable Value, DateOnly CountsFrom)? Read(GlobalVariableFormModel form, GlobalVariableKind kind)
    {
        (decimal percent, DateOnly countsFrom) = form.Read();
        Result<GlobalVariable, GlobalVariableError> value = GlobalVariablePresentation.Create(kind, percent);
        if (value.IsFailure)
        {
            // The first message for a field stays, so one that couldn't be read at all says that
            form.Errors.Add(GlobalVariableFormModel.PercentField, value.Error.Message);
        }

        return form.Errors.IsValid ? (value.Value, countsFrom) : null;
    }

    private static GlobalVariableFormModel WithError(GlobalVariableFormModel form, string field, GlobalVariableError error)
    {
        form.Errors.Add(field, error.Message);
        return form;
    }

    private static IResult Changed(HttpContext context, string message, GlobalVariablesModel section)
    {
        new HxResponse().Toast(message).ClosePanel().SwapInto(GlobalVariablesModel.Selector).Apply(context.Response);
        return Render.Fragment<GlobalVariablesSection>(section);
    }

    // htmx doesn't swap a 404, so a toast says what happened
    private static IResult Gone(HttpContext context)
    {
        new HxResponse().Toast("This value doesn't exist any more. Reload to see the values there are.", MnlTone.Error).ClosePanel().Apply(context.Response);
        return Results.NotFound();
    }

    // The history that is open on the page a form was sent from
    private static GlobalVariableKind? OpenHistory(HttpRequest request) =>
        Uri.TryCreate(request.Headers["HX-Current-URL"], UriKind.Absolute, out Uri? page)
            ? GlobalVariablePresentation.Find(QueryHelpers.ParseQuery(page.Query).GetValueOrDefault("history"))
            : null;
}
