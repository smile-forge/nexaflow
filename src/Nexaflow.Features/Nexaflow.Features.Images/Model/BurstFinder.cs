namespace Nexaflow.Features.Images.Model;

/// <summary>A run of near-identical shots: where each lies in the set, and which of them is the sharpest.</summary>
public sealed record Burst(IReadOnlyList<int> Shots, int Sharpest);

/// <summary>
/// The bursts in a set: neighbouring shots, in the set's order, taken within <see cref="MostApart"/> of each other, of one size
/// and looking alike — what a camera's burst mode or a held shutter leaves — each with its sharpest shot named, the one a reader
/// most likely keeps. Shots that do not say when they were taken are never put in one.
/// </summary>
public static class BurstFinder
{
    /// <summary>The longest gap between two shots of one burst.</summary>
    public static readonly TimeSpan MostApart = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Which shots could be in a burst by when they were taken alone: those with a neighbour in the set taken close enough. Only
    /// these need looking at, so a folder with no bursts costs no decoding.
    /// </summary>
    public static bool[] Neighboured(IReadOnlyList<DateTime?> taken)
    {
        var near = new bool[taken.Count];
        for (int i = 1; i < taken.Count; i++)
        {
            if (taken[i - 1] is not { } before || taken[i] is not { } after || (after - before).Duration() > MostApart) continue;
            near[i - 1] = true;
            near[i] = true;
        }
        return near;
    }

    public static IReadOnlyList<Burst> Find(IReadOnlyList<ShotLook?> shots)
    {
        var bursts = new List<Burst>();
        var run = new List<int>();

        void Close()
        {
            if (run.Count > 1)
                bursts.Add(new Burst([.. run], run.MaxBy(i => shots[i]!.Sharpness)));
            run.Clear();
        }

        for (int i = 0; i < shots.Count; i++)
        {
            if (shots[i] is not { } shot)
            {
                Close();
                continue;
            }
            if (run.Count > 0 && shots[run[^1]] is { } previous
                && (shot.Taken - previous.Taken).Duration() <= MostApart
                && previous.Width == shot.Width && previous.Height == shot.Height
                && previous.LooksLike(shot))
            {
                run.Add(i);
                continue;
            }
            Close();
            run.Add(i);
        }
        Close();
        return bursts;
    }
}
