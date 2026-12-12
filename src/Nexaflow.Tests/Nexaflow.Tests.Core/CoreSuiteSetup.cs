namespace Nexaflow.Tests.Core;

/// <summary>
/// Starts the world the suite runs in (<see cref="TestSession"/>). MSTest honours <c>[AssemblyInitialize]</c> only in the assembly
/// under test, so the suite keeps this hook of its own.
/// </summary>
[TestClass]
public static class CoreSuiteSetup
{
    [AssemblyInitialize]
    public static void Init(TestContext _)
    {
        TestSession.Start();
    }
}
