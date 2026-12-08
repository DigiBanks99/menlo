using Menlo.Api.Budget;
using Menlo.Api.Ui.Shared;
using Menlo.Lib.Budget.Errors;
using Menlo.Ui.Components;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Ui.Budgets;

/// <summary>
/// The responses the budget panels' handlers share when a change ends: both close the panel and raise
/// <see cref="UiEvents.BudgetChanged"/>, so the budget frame reloads and the page catches up.
/// </summary>
internal static class BudgetResponses
{
    /// <summary>Nothing to show in the panel: say why, close it, and reload the frame so the page catches up.</summary>
    public static IResult Gone(HttpContext context, BudgetError error) =>
        new HxResponse()
            .Toast(error.Message, MnlTone.Error)
            .ClosePanel()
            .Raise(UiEvents.BudgetChanged)
            .NoContent(context);

    /// <summary>The change is saved: say so, close the panel, and reload the frame.</summary>
    public static IResult Saved(HttpContext context, string message) =>
        new HxResponse()
            .Toast(message)
            .ClosePanel()
            .Raise(UiEvents.BudgetChanged)
            .NoContent(context);
}
