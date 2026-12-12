using Nexaflow.Localization;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Runtimes;

/// <summary>
/// The world a suite of the session runs in, started once as the suite starts (from its <c>[AssemblyInitialize]</c>). Its
/// configuration (<see cref="TestRuntimes.Config"/>), its <c>FeatureCatalog</c> and the crash and safety logs are in the test host's
/// own folders (<see cref="TestAppData"/>), never the user's. A test that reads what it registers or saves makes a configuration of
/// its own on top of this (<see cref="TestRuntimes.ConfigIn"/>).
/// It stands English from the source tree behind <c>Str</c>, as the feature suites do, so a message built with
/// <c>Str.Format(key, …)</c> reads as its sentence with its arguments in it rather than the bare key, starts the suite's UI thread
/// (<see cref="UiTurns"/>), makes its appearance and binds what this OS answers.
/// </summary>
public static class TestSession
{
    /// <summary>Starts the suite's world. Once, as the suite starts.</summary>
    public static void Start()
    {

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
