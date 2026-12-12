using Nexaflow.Localization;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Runtimes;

/// <summary>
/// The world a suite of the session runs in, started once as the suite starts (from its <c>[AssemblyInitialize]</c>): every in-process
/// test pointed at a throwaway config root instead of the developer's real <c>%APPDATA%\Smile\nexaflow</c>, by setting
/// <c>NEXAFLOW_CONFIG_DIR</c> for the test process as the UI tests set it for the launched app — so this process's folders
/// (<see cref="AppDataFolders"/>) are the root's. Without it, the suite's configuration (<see cref="TestRuntimes.Config"/>), its
/// <c>FeatureCatalog</c> and the crash and safety logs read and <b>write</b> the real config — and a headless catalog build there poisons
/// the running app, silently dropping every feature's theme contribution (missing <c>PostIt.*</c>). A test that reads what it registers
/// or saves makes a configuration of its own on top of this (<see cref="TestRuntimes.ConfigIn"/>).
/// It also stands English from the source tree behind <c>Str</c>, as the feature suites do, so a message built with
/// <c>Str.Format(key, …)</c> reads as its sentence with its arguments in it rather than the bare key, starts the suite's UI thread
/// (<see cref="UiTurns"/>), makes its appearance and binds what this OS answers.
/// </summary>
public static class TestSession
{
    /// <summary>Starts the suite's world. Once, as the suite starts.</summary>
    public static void Start()
    {
        Environment.SetEnvironmentVariable(AppDataFolders.IsolatedRootVariable, TestTemp.CreateSubdirectory("config-").FullName);
        Str.Source = new EnglishTable(EnglishStringTable.Load());
        UiTurns.Start();
        TestRuntimes.MakeAppearance();
        // What this OS answers, bound as the app binds it: a folder listed or an icon drawn reads it.
        TestRuntimes.Native.Bind();
    }

    private sealed class EnglishTable(IReadOnlyDictionary<string, string> strings) : ILocalizedStringSource
    {
        public string? Find(string key) => strings.GetValueOrDefault(key);
    }
}
