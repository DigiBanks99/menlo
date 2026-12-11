using Microsoft.Playwright;
using System.Text.RegularExpressions;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// URL checks for the budget page, whose address also carries the categories the grid has open.
/// </summary>
internal static class PageUrlExtensions
{
    /// <summary>
    /// Waits until the page's address matches a pattern once the open categories (<c>&amp;open=all</c>, which tests use to
    /// see every line) are left out of it.
    /// </summary>
    public static Task UrlMatchesAsync(this IPage page, string pattern) =>
        page.WaitForURLAsync(url => Regex.IsMatch(url.Replace("&open=all", string.Empty, StringComparison.Ordinal), pattern), new() { Timeout = 5000 });
}
