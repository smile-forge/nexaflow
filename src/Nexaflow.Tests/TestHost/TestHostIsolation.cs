using System.Runtime.CompilerServices;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Hosting;

/// <summary>
/// Compiled into every test host (<c>Directory.Build.targets</c> beside this folder): the host is set apart from the user's own
/// app (<see cref="TestAppData"/>) before any of its code runs.
/// </summary>
internal static class TestHostIsolation
{
    [ModuleInitializer]
    internal static void SetApart() => TestAppData.SetApart();
}
