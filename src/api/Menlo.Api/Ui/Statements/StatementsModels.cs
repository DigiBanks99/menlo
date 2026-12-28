using Menlo.Api.Budget;
using Menlo.Api.Statements;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Statements.Errors;
using Menlo.Ui.Components;
using System.Globalization;

namespace Menlo.Api.Ui.Statements;

/// <summary>
/// The addresses of the statements pages and their actions.
/// </summary>
public static class StatementsUrls
{
    /// <summary>The list, and where the upload form posts.</summary>
    public const string Path = "/statements";

    /// <summary>The list, closing back to a budget view.</summary>
    public static string List(string budgetView) => $"{Path}?view={Uri.EscapeDataString(budgetView)}";

    /// <summary>A year's planned lines with no payment, closing back to where it was opened from.</summary>
    public static string NotFound(int year, string view) => $"{Path}/not-found?year={year.ToString(CultureInfo.InvariantCulture)}&view={Uri.EscapeDataString(view)}";

    /// <summary>A statement's page.</summary>
    public static string Statement(Guid id) => $"{Path}/{id}";

    /// <summary>Where the days a statement covers are sent.</summary>
    public static string Period(Guid id) => $"{Path}/{id}/period";

    /// <summary>Where Discard sends its request.</summary>
    public static string Discard(Guid id) => $"{Path}/{id}/discard";

    /// <summary>Where Confirm sends its request.</summary>
    public static string Confirm(Guid id) => $"{Path}/{id}/confirm";

    /// <summary>One row, where a choice is saved.</summary>
    public static string Row(Guid id, int position) => $"{Path}/{id}/rows/{position.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The form that changes a row, and where it asks for itself again.</summary>
    public static string RowForm(Guid id, int position) => $"{Row(id, position)}/form";

    /// <summary>Where a row that couldn't be read is marked as seen.</summary>
    public static string RowSeen(Guid id, int position) => $"{Row(id, position)}/seen";

    /// <summary>Where the page asks for the lines the agent has suggested since it was shown.</summary>
    public static string Suggestions(Guid id) => $"{Path}/{id}/suggestions";

    /// <summary>A year's budget, where the lines its rows go on are added.</summary>
    public static string Budget(int year) => $"/budgets?year={year.ToString(CultureInfo.InvariantCulture)}";
}

/// <summary>
/// The upload form.
/// </summary>
/// <param name="Members">The members to choose from.</param>
/// <param name="MemberId">The chosen member's id, or null for none.</param>
/// <param name="Errors">What was wrong with the upload.</param>
public sealed record StatementUploadFormModel(IReadOnlyList<MnlOption> Members, string? MemberId, FormErrors Errors)
{
    /// <summary>Where the form posts.</summary>
    public string Action => StatementsUrls.Path;

    /// <summary>What may be uploaded.</summary>
    public string Hint => $"An FNB cheque account or credit card statement, up to {StatementUpload.MaxPdfMegabytes} MB. Menlo keeps the rows, not the PDF.";

    /// <summary>
    /// The form for a member: the one chosen before, or the one who is signed in.
    /// </summary>
    public static StatementUploadFormModel For(IReadOnlyList<MemberDto> members, Guid? memberId) => new(
        [.. members.Select(member => new MnlOption(member.Id.ToString(), member.DisplayName))],
        memberId?.ToString(),
        FormErrors.None);

    /// <summary>The form again, with why the upload was refused beside the field it is about.</summary>
    public StatementUploadFormModel Refused(StatementError error) => this with
    {
        Errors = FormErrors.None.Add(
            error is UnknownStatementMemberError ? StatementUpload.MemberField : StatementUpload.PdfField,
            error.Message)
    };
}

/// <summary>
/// One statement in the list.
/// </summary>
/// <param name="Url">Its page.</param>
/// <param name="Title">Whose it is and the kind of account.</param>
/// <param name="Details">The days it covers, its rows and when it was uploaded.</param>
/// <param name="Waiting">How many rows still have to be decided, in words, or null when it is finished.</param>
public sealed record StatementListItemModel(string Url, string Title, string Details, string? Waiting)
{
    public static StatementListItemModel From(StatementSummary statement, IReadOnlyList<MemberDto> members) => new(
        StatementsUrls.Statement(statement.Id),
        $"{StatementsPresentation.Member(members, statement.MemberId)} · {StatementsPresentation.Layout(statement.Layout)}",
        $"{StatementsPresentation.Period(statement.FirstDay, statement.LastDay)} · {StatementsPresentation.Rows(statement.Rows)} · Uploaded {StatementsPresentation.Uploaded(statement.UploadedAt)}",
        statement.IsFinished ? null : StatementsPresentation.RowsToDecide(statement.Undecided));

    /// <summary>The statements that still have rows to decide, as the budget's side rail lists them.</summary>
    public static IReadOnlyList<StatementListItemModel> WaitingFrom(IReadOnlyList<StatementSummary> statements, IReadOnlyList<MemberDto> members) =>
        [.. statements.Where(statement => !statement.IsFinished).Select(statement => From(statement, members))];
}

/// <summary>
/// The statements page: the upload form and the statements, newest first.
/// </summary>
/// <param name="Form">The upload form.</param>
/// <param name="Statements">The statements.</param>
/// <param name="CloseUrl">The address Close goes back to.</param>
public sealed record StatementsPageModel(StatementUploadFormModel Form, IReadOnlyList<StatementListItemModel> Statements, string CloseUrl);

/// <summary>
/// The form that asks for the days a statement covers.
/// </summary>
/// <param name="Action">Where it posts.</param>
/// <param name="FirstDay">The first day, as typed.</param>
/// <param name="LastDay">The last day, as typed.</param>
/// <param name="Errors">What was wrong with them.</param>
public sealed record StatementPeriodFormModel(string Action, string? FirstDay, string? LastDay, FormErrors Errors)
{
    /// <summary>The form field for the first day.</summary>
    public const string FirstDayField = "firstDay";

    /// <summary>The form field for the last day.</summary>
    public const string LastDayField = "lastDay";
}
