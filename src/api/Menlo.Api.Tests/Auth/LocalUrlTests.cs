using Menlo.Api.Auth;

namespace Menlo.Api.Tests.Auth;

/// <summary>
/// Tests for LocalUrl.
/// </summary>
public sealed class LocalUrlTests
{
    [Test]
    [Arguments("/", true)]
    [Arguments("/budgets?x=1", true)]
    [Arguments("//evil.example", false)]
    [Arguments("/\\evil.example", false)]
    [Arguments("https://evil.example", false)]
    [Arguments("home", false)]
    [Arguments("", false)]
    [Arguments(null, false)]
    public async Task GivenAnAddress_WhenCheckingIfItIsLocal(string? url, bool expected)
    {
        LocalUrl.IsLocal(url).ShouldBe(expected);
        await Task.CompletedTask;
    }

    [Test]
    [Arguments("/", "/")]
    [Arguments("/budgets?x=1", "/budgets?x=1")]
    [Arguments("//evil.example", "/")]
    [Arguments("/\\evil.example", "/")]
    [Arguments("https://evil.example", "/")]
    [Arguments("home", "/")]
    [Arguments("", "/")]
    [Arguments(null, "/")]
    public async Task GivenAnAddress_WhenFallingBackToTheRoot(string? url, string expected)
    {
        LocalUrl.OrRoot(url).ShouldBe(expected);
        await Task.CompletedTask;
    }
}
