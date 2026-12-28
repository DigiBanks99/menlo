namespace Menlo.Api.Statements;

/// <summary>
/// Registers what reads and keeps statements.
/// </summary>
public static class StatementServices
{
    public static IHostApplicationBuilder AddMenloStatements(this IHostApplicationBuilder builder)
    {
        builder.Services.AddOptions<StatementOptions>().Bind(builder.Configuration.GetSection(StatementOptions.SectionName));
        builder.Services.AddOptions<StatementSuggestionOptions>().Bind(builder.Configuration.GetSection(StatementSuggestionOptions.SectionName));
        builder.Services.AddHostedService<StatementSuggestionWorker>();
        builder.Services.AddSingleton<StatementReader>();
        builder.Services.AddScoped<StatementReviewer>();
        builder.Services.AddScoped<StatementHandlers>();
        builder.Services.AddScoped<PlannedNotFoundHandler>();
        builder.Services.AddScoped<Menlo.Api.Ui.Statements.StatementReviewLoader>();
        return builder;
    }
}
