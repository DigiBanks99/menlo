namespace Menlo.DemoHousehold;

/// <summary>
/// Runs a command: "stories" writes the model's stories to a file, and without it the household is saved for local
/// development.
/// </summary>
internal static class DemoHouseholdApp
{
    public static Task Main(string[] args) => args is ["stories", .. string[] rest] ? StoriesCommand.RunAsync(rest) : FillCommand.RunAsync(args);
}
