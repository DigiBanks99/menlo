using TUnit.Core.Interfaces;

namespace Menlo.Api.Tests.E2E;

/// <summary>
/// How many browser tests run at once. Each one starts its own app and its own browser page, and TUnit's default is
/// four times the processor count: on a four-core runner that starves the apps, and a click's request waits
/// seconds for a reply, which fails whichever test is unlucky.
/// </summary>
public sealed class BrowserParallelLimit : IParallelLimit
{
    public int Limit => 1;
}
