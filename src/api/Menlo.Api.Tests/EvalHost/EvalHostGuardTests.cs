using Menlo.EvalHost;

namespace Menlo.Api.Tests.EvalHost;

public sealed class EvalHostGuardTests : TestFixture
{
    [Test]
    [Arguments("Production")]
    [Arguments("Staging")]
    [Arguments("Test")]
    [Arguments("")]
    public void GivenAnEnvironmentOtherThanDevelopment_WhenTheEvalHostStarts(string environment)
    {
        InvalidOperationException exception = Should.Throw<InvalidOperationException>(
            () => EvalHostGuard.EnsureDevelopment(environment));

        exception.Message.ShouldContain("only runs in the Development environment");
    }

    [Test]
    [Arguments("Development")]
    [Arguments("development")]
    public void GivenTheDevelopmentEnvironment_WhenTheEvalHostStarts(string environment) =>
        Should.NotThrow(() => EvalHostGuard.EnsureDevelopment(environment));

    [Test]
    public void GivenNoEnvironmentIsSet_WhenTheEvalHostStarts()
    {
        string environment = EvalHostGuard.CurrentEnvironment(_ => null);

        environment.ShouldBe("Production");
        Should.Throw<InvalidOperationException>(() => EvalHostGuard.EnsureDevelopment(environment));
    }

    [Test]
    public void GivenOnlyDotnetEnvironmentIsSet_WhenTheEvalHostStarts() =>
        EvalHostGuard.CurrentEnvironment(name => name == "DOTNET_ENVIRONMENT" ? "Development" : null).ShouldBe("Development");
}
