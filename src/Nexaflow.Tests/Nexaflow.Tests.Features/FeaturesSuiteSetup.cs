using Nexaflow.IO.Native;

namespace Nexaflow.Tests.Features;

/// <summary>
/// What the shell, chat, search and project-management suite runs in, set up once. MSTest honours <c>[AssemblyInitialize]</c> only in
/// the assembly under test, so the suite keeps this hook of its own.
/// </summary>
[TestClass]
public static class FeaturesSuiteSetup
{
    [AssemblyInitialize]
    public static void Init(TestContext _)
    {
        NativeSystem.ForThisMachine().Bind();
        Localization.EnglishStrings.Use();
        FeaturesAvalonia.Start();
    }
}
