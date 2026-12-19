using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using Nexaflow.Features.Common;
using Nexaflow.Session.Models;
using Nexaflow.Session.Services;
using Nexaflow.Tests.Runtimes;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The four picture models an Artist page runs on — restoring, picking things out, erasing and scene depth — as fakes that answer at
/// once and alike every time, given to one runtime alone. The suite runs with none, so every other runtime's page still says this
/// machine cannot run them; a runtime made by <see cref="Runtime"/> has these, built into its features as the host's own are, so a
/// button and the tool that does what it does are proved to leave a picture alike.
/// </summary>
internal sealed class PictureModelDoubles
{
    private static readonly ConditionalWeakTable<WorkspaceRuntime, PictureModelDoubles> Given = [];

    static PictureModelDoubles()
    {
        // As the host provides the app-wide tools, but each runtime's own: a runtime given none is handed none, as before.
        var injectables = TestRuntimes.Features.Injector.Injectables;
        Supply<IPictureTools>(injectables, doubles => doubles.Restoring);
        Supply<IPictureSelection>(injectables, doubles => doubles.Picking);
        Supply<IPictureErasing>(injectables, doubles => doubles.Erasing);
        Supply<ISceneDepth>(injectables, doubles => doubles.Depth);
        Supply<IPageReading>(injectables, doubles => doubles.Reading);
    }

    private static void Supply<T>(FeatureInjectables injectables, Func<PictureModelDoubles, T> engine) where T : class =>
        injectables.Add($"{typeof(T).Name} doubles a runtime of the agent suite is given", asked => asked == typeof(T),
                        (_, runtime) => Supplied.With(Given.TryGetValue(runtime, out var doubles) ? engine(doubles) : null));

    public Restorer Restoring { get; } = new();

    public Picker Picking { get; } = new();

    public Rubber Erasing { get; } = new();

    public Ramp Depth { get; } = new();

    public Unfetched Reading { get; } = new();

    /// <summary>A runtime whose pages run on a new set of these, and the set.</summary>
    public static (WorkspaceRuntime Runtime, PictureModelDoubles Models) Runtime()
    {
        var runtime = TestRuntimes.Unstarted();
        return (runtime, For(runtime));
    }

    /// <summary>A new set of these, which the pages of <paramref name="runtime"/> run on from now on.</summary>
    public static PictureModelDoubles For(WorkspaceRuntime runtime)
    {
        var doubles = new PictureModelDoubles();
        Given.Add(runtime, doubles);
        return doubles;
    }

    /// <summary>What every double says of its models: here, and nothing to fetch.</summary>
    internal abstract class Ready : IToolModels
    {
        public ToolModelsState State => ToolModelsState.Ready;
        public long DownloadBytes => 0;
        public int DownloadPercent => 0;
        public string? DownloadFailure => null;
        public abstract string ModelsVersion { get; }
        public event EventHandler? Changed { add { } remove { } }
        public void Download() { }
    }

    /// <summary>Restores by making the picture so many times larger, each pixel a square of itself; counts the faces it was asked to remake as one.</summary>
    internal sealed class Restorer : Ready, IPictureTools
    {
        public override string ModelsVersion => "restorer-double-1";

        public int Asks;

        public bool Restores(int width, int height, int scale) => true;

        public Task<PictureRestoration> RestoreAsync(PictureRestoreRequest request, IProgress<double>? progress, CancellationToken ct)
        {
            Interlocked.Increment(ref Asks);
            int scale = request.Scale, width = request.Width * scale, height = request.Height * scale;
            var source = request.Pixels.Span;
            var pixels = new byte[width * height * 4];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    source.Slice(((y / scale) * request.Width + x / scale) * 4, 4).CopyTo(pixels.AsSpan((y * width + x) * 4, 4));
            return Task.FromResult(new PictureRestoration(width, height, request.Faces ? 1 : 0, new Owned(pixels)));
        }
    }

    /// <summary>
    /// Picks out a box: the one drawn, or a third of the picture each way round the first click on a thing. Every phrase but
    /// "nothing" finds one thing, the middle third of the picture.
    /// </summary>
    internal sealed class Picker : Ready, IPictureSelection
    {
        public override string ModelsVersion => "picker-double-1";

        public Task<IPictureSelectionSession> OpenAsync(ReadOnlyMemory<byte> rgba, int width, int height, CancellationToken ct) =>
            Task.FromResult<IPictureSelectionSession>(new Session(width, height));

        private sealed class Session(int width, int height) : IPictureSelectionSession
        {
            public int Width => width;
            public int Height => height;

            public Task<PictureMask> SelectAsync(IReadOnlyList<PicturePoint> points, PictureBox? box, int maskWidth, int maskHeight, CancellationToken ct)
            {
                var around = box ?? (points.FirstOrDefault(p => p.Include) is { } click
                    ? new PictureBox(click.X - width / 6.0, click.Y - height / 6.0, click.X + width / 6.0, click.Y + height / 6.0)
                    : null);
                return Task.FromResult(around is null ? new PictureMask(new byte[maskWidth * maskHeight], maskWidth, maskHeight, null) : Mask(around, maskWidth, maskHeight));
            }

            public Task<IReadOnlyList<PictureFind>> FindAsync(string phrase, IReadOnlyList<PictureExample> examples, int maskWidth, int maskHeight, CancellationToken ct)
            {
                if (phrase.Trim() == "nothing") return Task.FromResult<IReadOnlyList<PictureFind>>([]);
            // People stand one on each side, the one on the left the surer; anything else lies in the middle.
                if (phrase.Contains("person", StringComparison.OrdinalIgnoreCase) || phrase.Contains("man", StringComparison.OrdinalIgnoreCase))
                {
                    var left = new PictureBox(width * 0.1, height * 0.2, width * 0.35, height * 0.9);
                    var right = new PictureBox(width * 0.65, height * 0.2, width * 0.9, height * 0.9);
                    return Task.FromResult<IReadOnlyList<PictureFind>>([new PictureFind(0.95, left, Mask(left, maskWidth, maskHeight)),
                                                                        new PictureFind(0.85, right, Mask(right, maskWidth, maskHeight))]);
                }
                var middle = new PictureBox(width / 3.0, height / 3.0, width * 2 / 3.0, height * 2 / 3.0);
                var mask = Mask(middle, maskWidth, maskHeight);
                return Task.FromResult<IReadOnlyList<PictureFind>>([new PictureFind(0.9, middle, mask)]);
            }

            private PictureMask Mask(PictureBox box, int maskWidth, int maskHeight)
            {
                var clipped = new PictureBox(Math.Max(0, box.Left), Math.Max(0, box.Top), Math.Min(width, box.Right), Math.Min(height, box.Bottom));
                double sx = (double)maskWidth / width, sy = (double)maskHeight / height;
                var pixels = new byte[maskWidth * maskHeight];
                for (int y = (int)(clipped.Top * sy); y < (int)(clipped.Bottom * sy); y++)
                    for (int x = (int)(clipped.Left * sx); x < (int)(clipped.Right * sx); x++) pixels[y * maskWidth + x] = 255;
                return new PictureMask(pixels, maskWidth, maskHeight, clipped);
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    /// <summary>Erases by painting what the mask covers one green.</summary>
    internal sealed class Rubber : Ready, IPictureErasing
    {
        public override string ModelsVersion => "rubber-double-1";

        public int Asks;

        public Task<PictureErasure> EraseAsync(PictureEraseRequest request, IProgress<double>? progress, CancellationToken ct)
        {
            Interlocked.Increment(ref Asks);
            var pixels = request.Pixels.ToArray();
            var mask = request.Mask.Span;
            for (int p = 0; p < mask.Length; p++)
                if (mask[p] != 0) (pixels[p * 4], pixels[p * 4 + 1], pixels[p * 4 + 2]) = ((byte)10, (byte)220, (byte)90);
            return Task.FromResult(new PictureErasure(1, new Owned(pixels)));
        }
    }

    /// <summary>A scene that runs from near on the left to far on the right.</summary>
    internal sealed class Ramp : Ready, ISceneDepth
    {
        public override string ModelsVersion => "ramp-double-1";

        public int Asks;

        public Task<SceneDepthEstimate> EstimateAsync(SceneDepthRequest request, CancellationToken ct)
        {
            Interlocked.Increment(ref Asks);
            const int width = 48, height = 32;
            var disparity = new float[width * height];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++) disparity[y * width + x] = 10f * (1 - x / (float)(width - 1)) + 0.01f;
            return Task.FromResult(new SceneDepthEstimate(width, height, new Owned(MemoryMarshal.AsBytes(disparity.AsSpan()).ToArray())));
        }
    }

    private sealed class Owned(byte[] bytes) : IMemoryOwner<byte>
    {
        public Memory<byte> Memory => bytes;
        public void Dispose() { }
    }

    /// <summary>Page reading this machine runs once its models are fetched, which they are not: offered for download, reading nothing.</summary>
    internal sealed class Unfetched : IPageReading
    {
        public int DownloadsAsked;

        public ToolModelsState State => ToolModelsState.NotDownloaded;
        public long DownloadBytes => 1_000_000;
        public int DownloadPercent => 0;
        public string? DownloadFailure => null;
        public string ModelsVersion => "reading-double-1";
        public event EventHandler? Changed { add { } remove { } }
        public void Download() => Interlocked.Increment(ref DownloadsAsked);
        public int PagesAtOnce => 1;

        public Task<TextOnPicture> FindTextAsync(ReadOnlyMemory<byte> rgba, int width, int height, CancellationToken ct) =>
            throw new InvalidOperationException("Page reading is not downloaded.");

        public Task<IReadOnlyList<PageBlock>> ReadPageAsync(string picture, IProgress<PageBlock>? read, CancellationToken ct) =>
            throw new InvalidOperationException("Page reading is not downloaded.");
    }
}
