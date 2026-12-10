using Microsoft.Extensions.Hosting;

namespace Menlo.EvalHost;

/// <summary>The eval host signs in anyone who holds its token, so it only ever runs in Development.</summary>
internal static class EvalHostGuard
{
    /// <summary>The environment name the process runs under: <c>ASPNETCORE_ENVIRONMENT</c>, then <c>DOTNET_ENVIRONMENT</c>, else Production.</summary>
    public static string CurrentEnvironment(Func<string, string?>? variable = null)
    {
        variable ??= Environment.GetEnvironmentVariable;
        return variable("ASPNETCORE_ENVIRONMENT") is { Length: > 0 } aspnet ? aspnet
            : variable("DOTNET_ENVIRONMENT") is { Length: > 0 } dotnet ? dotnet
            : Environments.Production;
    }

    /// <summary>Throws unless <paramref name="environment"/> is Development.</summary>
    public static void EnsureDevelopment(string environment)
    {
        if (!string.Equals(environment, Environments.Development, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"The eval host only runs in the Development environment, not '{environment}'. It signs in anyone who holds its token.");
        }
    }
}
