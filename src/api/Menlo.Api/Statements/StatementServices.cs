namespace Menlo.Api.Statements;

/// <summary>
/// Registers what reads and keeps statements.
/// </summary>
public static class StatementServices
{
    public static IHostApplicationBuilder AddMenloStatements(this IHostApplicationBuilder builder)
    {
        builder.Services.AddOptions<StatementOptions>().Bind(builder.Configuration.GetSection(StatementOptions.SectionName));
        builder.Services.AddSingleton<StatementReader>();
        builder.Services.AddScoped<StatementHandlers>();
        return builder;
    }
}
