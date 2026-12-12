using System;
using System.Threading;

namespace Nexaflow.Tests.Fixtures;

/// <summary>
/// Sets a test host apart from the user's own app: its configuration, drafts, cache and what else the app keeps under the folders
/// a run can name (<see cref="AppLaunchRecipe.ConfigDirVariable"/>) go in a folder of the host's own in <see cref="TestTemp"/>, as
/// those of an app launched for a journey go in that journey's. Every test host does this as it loads
/// (<c>TestHost/TestHostIsolation.cs</c>), so no suite has to remember to, and nothing else says where a host's app data is.
/// </summary>
public static class TestAppData
{
    private static readonly Lazy<string> Folder =
        new(() => TestTemp.CreateSubdirectory("app-data-").FullName, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>The folder this host's app data is in. It goes with the host.</summary>
    public static string Root => Folder.Value;

    /// <summary>Points this process at <see cref="Root"/>. Safe to ask for again.</summary>
    public static void SetApart() => Environment.SetEnvironmentVariable(AppLaunchRecipe.ConfigDirVariable, Root);
}
