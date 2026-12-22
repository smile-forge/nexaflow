using Nexaflow.Features.Video.Models;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Viewers.Video;

/// <summary>The player over a real video, closed as it opens. What goes wrong there is libVLC ending the process, not an exception.</summary>
[TestClass]
[CoversNode("video-engine")]
public class VideoPlayerTests
{
    [TestMethod]
    public async Task APlayerClosedAsItOpens_IsLetGoWithoutFreeingWhatIsBeingRead()
    {
        var video = TestSampleData.Path("video-formats", "pattern.mkv");
        using (var whole = new VideoPlayer(hardwareDecoding: false))
        {
            await whole.OpenAsync(video, "clip", "MP4", null, CancellationToken.None);
            Assert.IsGreaterThan(0, whole.DurationMs, "opened and left open, it says how long the video is");
        }

        // Closed a little later each time, so the closing falls at every point of the opening.
        await Task.WhenAll(Enumerable.Range(0, 60).Select(async at =>
        {
            var player = new VideoPlayer(hardwareDecoding: false);
            var opening = player.OpenAsync(video, "clip", "MP4", null, CancellationToken.None);
            await Task.WhenAny(opening, Task.Delay(at * 2));
            player.Dispose();
            try { await opening; }
            catch (OperationCanceledException) { }   // closed before it had opened
        }));
    }
}
