using Menlo.Api.Budget;
using Menlo.Api.Statements;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Statements.Entities;
using Menlo.Lib.Statements.Enums;
using Menlo.Lib.Statements.Errors;
using Menlo.Ui.Components;
using Menlo.Ui.Utilities;

namespace Menlo.Api.Ui.Statements;

/// <summary>
/// The addresses of the statements pages and their actions.
/// </summary>
public static class StatementsUrls
{
    /// <summary>The list, and where the upload form posts.</summary>
    public const string Path = "/statements";

    /// <summary>A statement's page.</summary>
    public static string Statement(Guid id) => $"{Path}/{id}";

    /// <summary>Where the days a statement covers are sent.</summary>
    public static string Period(Guid id) => $"{Path}/{id}/period";

    /// <summary>Where Discard sends its request.</summary>
    public static string Discard(Guid id) => $"{Path}/{id}/discard";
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
public sealed record StatementListItemModel(string Url, string Title, string Details)
{
    public static StatementListItemModel From(StatementSummary statement, IReadOnlyList<MemberDto> members) => new(
        StatementsUrls.Statement(statement.Id),
        $"{StatementPageModel.MemberName(members, statement.MemberId)} · {StatementsPresentation.Layout(statement.Layout)}",
        $"{StatementsPresentation.Period(statement.FirstDay, statement.LastDay)} · {StatementsPresentation.Rows(statement.Rows)} · Uploaded {StatementsPresentation.Uploaded(statement.UploadedAt)}");
}

/// <summary>
/// The statements page: the upload form and the statements, newest first.
/// </summary>
public sealed record StatementsPageModel(StatementUploadFormModel Form, IReadOnlyList<StatementListItemModel> Statements);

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

/// <summary>
/// One row of the statement's table.
/// </summary>
/// <param name="Date">The date, or empty for an unread row.</param>
/// <param name="Description">The description or, for an unread row, the line as printed.</param>
/// <param name="MoneyIn">The amount, when money came in.</param>
/// <param name="MoneyOut">The amount, when money went out.</param>
/// <param name="IsUnread">Whether the row couldn't be read.</param>
/// <param name="HasGap">Whether its balance doesn't follow from the row before.</param>
public sealed record StatementRowModel(string Date, string Description, string MoneyIn, string MoneyOut, bool IsUnread, bool HasGap)
{
    public static StatementRowModel From(StatementRow row)
    {
        string amount = row.Amount is { } money ? MoneyFormat.Rand(money.Amount) : string.Empty;

        return new StatementRowModel(
            StatementsPresentation.RowDate(row),
            row.Text.Length > 0 ? row.Text : "No description",
            row.Direction == StatementDirection.MoneyIn ? amount : string.Empty,
            row.Direction == StatementDirection.MoneyOut ? amount : string.Empty,
            !row.IsRead,
            row.BalanceFollows == false);
    }
}

/// <summary>
/// A statement's page.
/// </summary>
/// <param name="Member">Whose account it is.</param>
/// <param name="Layout">The kind of account.</param>
/// <param name="Period">The days it covers.</param>
/// <param name="PeriodForm">The form that asks for those days, or null when they are known.</param>
/// <param name="Unread">How many rows couldn't be read, in words, or null when all were.</param>
/// <param name="HasGaps">Whether a balance somewhere doesn't follow from the row before.</param>
/// <param name="Rows">The rows, in statement order.</param>
/// <param name="DiscardUrl">Where Discard sends its request.</param>
public sealed record StatementPageModel(
    string Member,
    string Layout,
    string Period,
    StatementPeriodFormModel? PeriodForm,
    string? Unread,
    bool HasGaps,
    IReadOnlyList<StatementRowModel> Rows,
    string DiscardUrl)
{
    /// <summary>The question Discard asks before it goes ahead.</summary>
    public const string DiscardConfirm = "Discard this statement? Its rows are deleted for good.";

    /// <summary>What a gap means.</summary>
    public const string GapMessage = "Some balances don't follow from the row before. A row may be missing there.";

    public static StatementPageModel From(Statement statement, IReadOnlyList<MemberDto> members)
    {
        Guid id = statement.Id.Value;

        return new StatementPageModel(
            MemberName(members, statement.MemberId.Value),
            StatementsPresentation.Layout(statement.Layout),
            StatementsPresentation.Period(statement.FirstDay, statement.LastDay),
            statement.HasPeriod ? null : new StatementPeriodFormModel(StatementsUrls.Period(id), null, null, FormErrors.None),
            StatementsPresentation.UnreadRows(statement.Rows.Count(row => !row.IsRead)),
            statement.Rows.Any(row => row.BalanceFollows == false),
            [.. statement.Rows.Select(StatementRowModel.From)],
            StatementsUrls.Discard(id));
    }

    internal static string MemberName(IReadOnlyList<MemberDto> members, Guid id) =>
        members.FirstOrDefault(member => member.Id == id)?.DisplayName ?? "Unknown member";
}
