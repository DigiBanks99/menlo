namespace Menlo.Api.Insights;

/// <summary>
/// Registers the runs that work out Insights. The budget agent's nightly worker starts the one of each night.
/// </summary>
public static class InsightsServiceCollectionExtensions
{
    public static IHostApplicationBuilder AddMenloInsights(this IHostApplicationBuilder builder)
    {
        builder.Services.AddOptions<InsightsOptions>()
            .Bind(builder.Configuration.GetSection(InsightsOptions.SectionName))
            .Validate(o => o.EveryDays >= 1, $"{InsightsOptions.SectionName}:EveryDays must be 1 or more.")
            .Validate(o => o.RunTimeout > TimeSpan.Zero, $"{InsightsOptions.SectionName}:RunTimeout must be positive.")
            .ValidateOnStart();
        builder.Services.AddSingleton<InsightsRuns>();
        builder.Services.AddScoped<StoryTexts>();
        return builder;
    }
}
