using Nexaflow.Tests.Runtimes;

namespace Nexaflow.Tests.Agent;

/// <summary>The agent suite's world: the session as the app builds it, started once as the suite starts (<see cref="TestSession"/>).</summary>
[TestClass]
public static class AgentSession
{
    [AssemblyInitialize]
    public static void Init(TestContext _) => TestSession.Start();
}
