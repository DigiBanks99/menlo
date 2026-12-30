using CSharpFunctionalExtensions;
using Menlo.Api.Budget;
using Menlo.Api.Receipts;
using Menlo.Api.Statements;
using Menlo.Api.Ui.Shared;
using Menlo.Application.Purchases;
using Menlo.Lib.Budget;
using Menlo.Lib.Budget.Errors;
using Menlo.Lib.Home;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Menlo.Api.Ui.Home;

internal static class HomeEndpoints
{
    public static IEndpointRouteBuilder MapHomePage(this IEndpointRouteBuilder app)
    {
        app.MapGet("/", Page);
        return app;
    }

    private static async Task<RazorComponentResult<HomePage>> Page(
        HttpContext context,
        [FromServices] IConfiguration configuration,
        [FromServices] BudgetViewHandlers views,
        [FromServices] ReceiptHandlers receipts,
        [FromServices] StatementHandlers statements,
        [FromServices] MemberHandlers members,
        [FromServices] ItemSorting sorting,
        [FromServices] TimeProvider time,
        CancellationToken cancellationToken)
    {
        DateOnly today = BudgetCalendar.Today(time.GetUtcNow());
        if (!configuration.GetValue<bool>(PageContext.BudgetFeatureFlag))
        {
            return Render.Page<HomePage>(context, HomePageModel.SwitchedOff(today));
        }

        Result<MonthOutlook, BudgetError> read = await views.GetOutlookAsync(cancellationToken);

        // The only refusal is a year without a budget
        if (read.IsFailure)
        {
            return Render.Page<HomePage>(context, HomePageModel.WithoutBudget(today));
        }

        (ExpectedNets nets, BudgetAttention budget) = read.Value;

        // A new kind of task is one more entry here, in the order kinds are listed within a level
        HomeTaskPanel tasks = HomeTaskPanel.Of(
            BudgetTasks.OfTriggers(budget.Triggers, today),
            ReceiptTasks.Of(await receipts.ListToCheckAsync(cancellationToken), today),
            StatementTasks.Of(await statements.ListUnfinishedAsync(cancellationToken), await members.ListAsync(cancellationToken), today),
            BudgetTasks.OfSuggestions(budget.Suggestions, today),
            BudgetTasks.OfLines(budget.Lines, today),
            PurchaseTasks.Of((await sorting.ListAsync(cancellationToken)).Count, today));

        return Render.Page<HomePage>(
            context,
            HomePageModel.Of(
                today,
                nets,
                tasks,
                HomeQuery.From(context.Request),
                HomeRegion.IsChoice(context.Request),
                HomeRegion.IsReload(context.Request)));
    }
}
