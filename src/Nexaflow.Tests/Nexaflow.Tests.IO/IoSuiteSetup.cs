using Nexaflow.IO.Native;

namespace Nexaflow.Tests.IO;

/// <summary>
/// What this OS answers, bound once for the suite as the app binds it (<see cref="NativeSystem.Bind"/>): the file system's listing
/// and the shell's icons and statuses read it. MSTest honours <c>[AssemblyInitialize]</c> only in the assembly under test, so the
/// suite keeps this hook of its own.
/// </summary>
[TestClass]
public static class IoSuiteSetup
{
    [AssemblyInitialize]
    public static void Init(TestContext _) => NativeSystem.ForThisMachine().Bind();
}
