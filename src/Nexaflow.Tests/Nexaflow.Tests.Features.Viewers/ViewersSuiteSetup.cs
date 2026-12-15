using Nexaflow.IO.Native;
using Nexaflow.IO.Common;
using Nexaflow.Features.Compressed.Handlers;

namespace Nexaflow.Tests.Features;

/// <summary>
/// What the viewer, editor and player suite runs in, set up once. MSTest honours <c>[AssemblyInitialize]</c> only in the assembly
/// under test, so the suite keeps this hook of its own.
/// </summary>
[TestClass]
public static class ViewersSuiteSetup
{
    [AssemblyInitialize]
    public static void Init(TestContext _)
    {
        NativeSystem.ForThisMachine().Bind();
        Localization.EnglishStrings.Use();
        AvaloniaPlatform.Start();

        // As the app's session does: the zip handler is brought in the first time a path has to be read as an archive — a Word or
        // OpenDocument package read where it stands — rather than registered before anything asks for it.
        VirtualFileSystem.Instance.HandlersFrom(static () => VirtualFileSystem.Instance.RegisterHandler(new ZipArchiveHandler()));
    }
}
