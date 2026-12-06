using CSharpFunctionalExtensions;
using Menlo.Api.Features;
using Menlo.Lib.Budget.Errors;
using IResult = Microsoft.AspNetCore.Http.IResult;

namespace Menlo.Api.Budget;

/// <summary>
/// The JSON endpoints for the budget agent: start a run ("Check now") and read how it stands. Like the other budget
/// endpoints, they answer 404 while <c>Features:Budget</c> is off.
/// </summary>
public static class BudgetAgentEndpoints
{
    public static IHostApplicationBuilder AddMenloBudgetAgent(this IHostApplicationBuilder builder)
    {
        builder.Services.AddOptions<BudgetAgentOptions>()
            .Bind(builder.Configuration.GetSection(BudgetAgentOptions.SectionName))
            .Validate(o => o.RunTimeout > TimeSpan.Zero, $"{BudgetAgentOptions.SectionName}:RunTimeout must be positive.")
            .Validate(o => o.PassTimeout > TimeSpan.Zero, $"{BudgetAgentOptions.SectionName}:PassTimeout must be positive.")
            .Validate(o => o.MissedAfter >= TimeSpan.Zero, $"{BudgetAgentOptions.SectionName}:MissedAfter can't be negative.")
            .ValidateOnStart();
        builder.Services.AddHttpClient(nameof(ModelProbe));
        builder.Services.AddSingleton<IModelProbe, ModelProbe>();
        builder.Services.AddSingleton<IAgentRunner, FollowAgentRunner>();
        builder.Services.AddSingleton<IYearAnalyst, YearAnalyst>();
        builder.Services.AddSingleton<BudgetAgent>();
        builder.Services.AddScoped<YearAnalysisHandlers>();
        builder.Services.AddScoped<BudgetAgentHandlers>();
        builder.Services.AddHostedService<BudgetAgentWorker>();
        return builder;
    }

    public static RouteGroupBuilder MapBudgetAgentEndpoints(this RouteGroupBuilder api)
    {
        RouteGroupBuilder agent = api
            .MapGroup("/budgets/{year:int}/agent")
            .WithTags("Budgets")
            .RequireBudgetFeature();

        agent.MapPost("/runs", StartRun)
            .WithName("StartBudgetAgentRun")
            .WithSummary("Starts a run of the agent for the year, or joins the one that is going. Answers at once with the run; it carries on in the background.")
            .Produces<AgentRunDto>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status404NotFound);

        agent.MapGet("/status", Status)
            .WithName("GetBudgetAgentStatus")
            .WithSummary("Reads how the agent stands: the last run, whether one is going, whether the model answers, and how many of its suggestions are open.")
            .Produces<AgentStatusDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return api;
    }

    private static async Task<IResult> StartRun(int year, BudgetAgentHandlers handlers, CancellationToken cancellationToken)
    {
        Result<AgentRunDto, BudgetError> started = await handlers.StartRunAsync(year, cancellationToken);

        return started.IsSuccess
            ? Results.Accepted($"/api/budgets/{year}/agent/status", started.Value)
            : BudgetEndpoints.Problem(started.Error, "The year has no budget", StatusCodes.Status404NotFound);
    }

    private static async Task<IResult> Status(int year, BudgetAgentHandlers handlers, CancellationToken cancellationToken)
    {
        Result<AgentStatusDto, BudgetError> status = await handlers.StatusAsync(year, cancellationToken);

        return status.IsSuccess
            ? Results.Ok(status.Value)
            : BudgetEndpoints.Problem(status.Error, "The year has no budget", StatusCodes.Status404NotFound);
    }
}
