using Menlo.AI.Extensions;
using Menlo.Application.Common;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Menlo.DemoHousehold;

/// <summary>
/// The command that has the model write the stories of a made-up household to a file, to score them. It is always the
/// household of <see cref="MadeUpHousehold.TestDate"/>, so that the facts are the same every time.
/// </summary>
internal static class StoriesCommand
{
    private const string Usage = "Use: stories <tuning|kept-apart> <file> [--times <how often each story is written>] [--year <only this year>]";

    public static async Task RunAsync(string[] args)
    {
        if (args is not [var name, var file, .. string[] options])
        {
            throw new ArgumentException(Usage, nameof(args));
        }

        MadeUpHousehold household = name switch
        {
            "tuning" => MadeUpHousehold.Tuning(MadeUpHousehold.TestDate),
            "kept-apart" => MadeUpHousehold.KeptApart(MadeUpHousehold.TestDate),
            _ => throw new ArgumentException(Usage, nameof(args))
        };

        HostApplicationBuilder builder = Host.CreateApplicationBuilder(options);
        DemoDatabase.EnsureAllowed(builder.Environment.EnvironmentName, builder.Configuration.GetConnectionString("menlo"));

        builder.AddMenloApplication();
        builder.AddMenloAi();
        builder.Services.AddScoped<DemoDatabase>();
        builder.Services.AddScoped<StoriesToFile>();
        builder.Services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new TestDay()));
        using IHost host = builder.Build();

        await using AsyncServiceScope scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<DemoDatabase>().FillAsync(household, builder.Environment.EnvironmentName, CancellationToken.None);
        await scope.ServiceProvider.GetRequiredService<StoriesToFile>().WriteAsync(
            file,
            builder.Configuration.GetValue("times", 1),
            builder.Configuration.GetValue<int?>("year"),
            CancellationToken.None);
    }

    private sealed class TestDay : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(MadeUpHousehold.TestDate, new TimeOnly(10, 0), TimeSpan.Zero);
    }
}
