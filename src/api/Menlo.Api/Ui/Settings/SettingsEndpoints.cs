using CSharpFunctionalExtensions;
using Menlo.Api.Auth.Policies;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.GlobalVariables;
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
            await variables.SectionAsync(GlobalVariableUi.Find(history), edit.Succeeded, focus: null, cancellationToken));
    }

    private static async Task<IResult> AddForm(string kind, [FromServices] GlobalVariablesUi variables, CancellationToken cancellationToken) =>
        GlobalVariableUi.Find(kind) is { } variable
            ? Render.Fragment<GlobalVariablePanel>(await variables.AddFormAsync(variable, cancellationToken))
            : Results.NotFound();

    private static async Task<IResult> Add(
        HttpContext context,
        string kind,
        [FromServices] IGlobalVariables globalVariables,
        [FromServices] GlobalVariablesUi variables,
        CancellationToken cancellationToken)
    {
        if (GlobalVariableUi.Find(kind) is not { } variable)
        {
            return Results.NotFound();
        }

        IFormCollection sent = await context.Request.ReadFormAsync(cancellationToken);
        GlobalVariableFormModel form = await variables.AddFormAsync(variable, sent, cancellationToken);
        if (form.Input.Asked() is { } asked)
        {
            return Render.Fragment<GlobalVariableForm>(form with { Input = asked });
        }

        if (form.Read() is not var (value, date))
        {
            return Render.Invalid<GlobalVariableForm>(form);
        }

        Result<GlobalVariableSaved, GlobalVariableError> added = await globalVariables.AddAsync(value, date, cancellationToken);
        if (added.IsFailure)
        {
            return Refused(form, added.Error);
        }

        return Changed(
            context,
            $"{Titled(value)} saved, from {GlobalVariablePresentation.Date(date)}.",
            added.Value,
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
            : Render.Fragment<GlobalVariablePanel>(await variables.EditFormAsync(entry, cancellationToken));
    }

    private static async Task<IResult> Correct(
        HttpContext context,
        Guid id,
        [FromServices] IGlobalVariables globalVariables,
        [FromServices] GlobalVariablesUi variables,
        CancellationToken cancellationToken)
    {
        GlobalVariableValueId valueId = new(id);
        if (await variables.FindAsync(valueId, cancellationToken) is not var (entry, _))
        {
            return Gone(context);
        }

        IFormCollection sent = await context.Request.ReadFormAsync(cancellationToken);
        GlobalVariableFormModel form = await variables.EditFormAsync(entry, sent, cancellationToken);
        if (form.Input.Asked() is { } asked)
        {
            return Render.Fragment<GlobalVariableForm>(form with { Input = asked });
        }

        if (form.Read() is not var (value, date))
        {
            return Render.Invalid<GlobalVariableForm>(form);
        }

        Result<GlobalVariableSaved, GlobalVariableError> corrected = await globalVariables.CorrectAsync(valueId, form.Version ?? 0, value, date, cancellationToken);
        if (corrected.IsFailure)
        {
            return corrected.Error switch
            {
                ValueNotFoundError => Gone(context),
                ValueChangedError changed => await ChangedByAnotherAsync(changed),
                _ => Refused(form, corrected.Error)
            };
        }

        return Changed(
            context,
            $"{form.Name} corrected{(GlobalVariablePresentation.Figure(value) is { } figure ? $": {figure}" : ",")} from {GlobalVariablePresentation.Date(date)}.",
            corrected.Value,
            await variables.SectionAsync(GlobalVariableUi.Of(value), canEdit: true, focus: null, cancellationToken));

        // The form starts again from what the other person saved
        async Task<IResult> ChangedByAnotherAsync(ValueChangedError changed)
        {
            if (await variables.FindAsync(valueId, cancellationToken) is not var (latest, _))
            {
                return Gone(context);
            }

            GlobalVariableFormModel again = await variables.EditFormAsync(latest, cancellationToken);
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

        Result<GlobalVariableSaved, GlobalVariableError> removed = await globalVariables.RemoveAsync(valueId, version ?? 0, cancellationToken);
        if (removed.IsFailure)
        {
            return removed.Error switch
            {
                ValueNotFoundError => Gone(context),
                ValueChangedError changed => Render.Invalid<GlobalVariableRemove>(
                    GlobalVariableRemoveModel.For(entry, history, $"{changed.Message} This is the value now.")),
                _ => Render.Invalid<GlobalVariableRemove>(GlobalVariableRemoveModel.For(entry, history, removed.Error.Message))
            };
        }

        GlobalVariableUi variable = GlobalVariableUi.Of(entry.Value);
        return Changed(
            context,
            $"{Titled(entry.Value)} removed.",
            removed.Value,
            await variables.SectionAsync(variable, canEdit: true, focus: variable, cancellationToken));
    }

    // Such as "Interest rate of 10.25%", or only the name of a variable that isn't a single figure
    private static string Titled(GlobalVariable value)
    {
        string name = GlobalVariableUi.Of(value).Name;
        return GlobalVariablePresentation.Figure(value) is { } figure ? $"{name} of {figure}" : name;
    }

    private static IResult Refused(GlobalVariableFormModel form, GlobalVariableError error)
    {
        if (error is DateTakenError)
        {
            form.Errors.Add(GlobalVariableFormModel.CountsFromField, error.Message);
        }
        else
        {
            form.Errors.AddForm(error.Message);
        }

        return Render.Invalid<GlobalVariableForm>(form);
    }

    private static IResult Changed(HttpContext context, string message, GlobalVariableSaved saved, GlobalVariablesModel section)
    {
        new HxResponse().Toast(string.Join(' ', [message, .. saved.Messages])).ClosePanel().SwapInto(GlobalVariablesModel.Selector).Apply(context.Response);
        return Render.Fragment<GlobalVariablesSection>(section);
    }

    // htmx doesn't swap a 404, so a toast says what happened
    private static IResult Gone(HttpContext context)
    {
        new HxResponse().Toast("This value doesn't exist any more. Reload to see the values there are.", MnlTone.Error).ClosePanel().Apply(context.Response);
        return Results.NotFound();
    }

    // The history that is open on the page a form was sent from
    private static GlobalVariableUi? OpenHistory(HttpRequest request) =>
        Uri.TryCreate(request.Headers["HX-Current-URL"], UriKind.Absolute, out Uri? page)
            ? GlobalVariableUi.Find(QueryHelpers.ParseQuery(page.Query).GetValueOrDefault("history"))
            : null;
}
