using Nexaflow.IO.Common;
using Nexaflow.Features.Audio;
using Nexaflow.Features.Audio.ViewModels;
using Nexaflow.Features.Common;
using NSubstitute;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Audio;

/// <summary>
/// Where the next player starts: the volume a player was moved to, and otherwise what Options says — a player closed without its volume
/// moved, as every open one is when Options saves, leaves what Options said.
/// </summary>
[TestClass]
[CoversNode("audio-volume")]
public class AudioVolumeTests
{
    private static AudioViewModel Player(AudioConfig config, IShellServices shell) =>
        new([TestSampleData.Path("audio", "tone_mono.wav")], 0, shell, VirtualFileSystem.Instance, config,
            ViewersSuiteSetup.Native.Sound, ViewersSuiteSetup.Songs);

    [TestMethod]
    [TestCategory("Unit")]
    public void APlayerClosedWithItsVolumeUnmoved_LeavesTheVolumeOptionsSet()
    {
        var config = new AudioConfig { Volume = 0.8 };
        var player = Player(config, Substitute.For<IShellServices>());

        config.Volume = 0.3;   // Options saves, then reopens the players its settings built
        player.Dispose();

        Assert.AreEqual(0.3, config.Volume, 1e-9, "a player that never moved its volume has nothing to say about it");
    }

    [TestMethod]
    [TestCategory("Unit")]
    public void AVolumeMovedInAPlayer_IsWhereTheNextOneStarts()
    {
        var config = new AudioConfig { Volume = 0.8 };
        var shell  = Substitute.For<IShellServices>();
        var player = Player(config, shell);

        player.Volume = 0.5;
        player.Dispose();

        Assert.AreEqual(0.5, config.Volume, 1e-9, "the volume the player was left at");
        shell.Received().SaveFeatureConfig(config);
        Assert.AreEqual(0.5, Player(config, shell).Volume, 1e-9, "the next player starts there");
    }
}
