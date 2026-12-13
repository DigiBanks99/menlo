namespace Menlo.Api.Auth;

/// <summary>
/// Decides whether a <c>returnUrl</c> stays on this site, so sign-in and sign-out can't bounce someone to another site.
/// </summary>
public static class LocalUrl
{
    /// <summary>
    /// Gets whether <paramref name="url"/> is a local path: it starts with a single <c>/</c>, not <c>//</c> or <c>/\</c>.
    /// </summary>
    /// <param name="url">The address to check.</param>
    public static bool IsLocal(string? url) =>
        !string.IsNullOrEmpty(url)
        && url[0] == '/'
        && (url.Length == 1 || (url[1] != '/' && url[1] != '\\'));

    /// <summary>
    /// Returns <paramref name="url"/> when it is a local path, otherwise <c>/</c>.
    /// </summary>
    /// <param name="url">The address to check.</param>
    public static string OrRoot(string? url) => IsLocal(url) ? url! : "/";
}
