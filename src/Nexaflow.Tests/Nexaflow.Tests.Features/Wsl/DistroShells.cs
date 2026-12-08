using Nexaflow.Features.Common;
using Nexaflow.Features.Wsl;
using Nexaflow.Features.Wsl.Services;
using Nexaflow.Features.Wsl.ViewModels;
using Nexaflow.IO.Terminal.Shells;
using NSubstitute;

namespace Nexaflow.Tests.Features.Wsl;

/// <summary>The WSL shell page over a route a test gives — a distro that is not there, or a real one — with its settings and a hub of
/// folder syncs of its own, as a workspace gives a page.</summary>
internal static class DistroShells
{
    public static WslShellViewModel Open(TerminalShellRoute route, IShellServices shell, IAIService? ai = null, WslConfig? config = null)
    {
        config ??= new WslConfig();
        return new WslShellViewModel(route, shell, ai ?? Substitute.For<IAIService>(), config, new FolderSyncs(config, shell, route.Files));
    }
}
