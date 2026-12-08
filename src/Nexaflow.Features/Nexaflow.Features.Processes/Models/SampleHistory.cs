namespace Nexaflow.Features.Processes.Models;

/// <summary>
/// The last minute of a once-a-second reading, oldest first, for a sparkline: a fixed number of samples, the oldest dropped as
/// each new one arrives.
/// </summary>
public sealed class SampleHistory(int capacity = 60)
{
    private static readonly double[] Ceilings = [5, 10, 25, 50, 100];

    private readonly Queue<double> _samples = new(capacity);

    /// <summary>The samples held, oldest first, as a list of their own — a chart holds it while the next one arrives.</summary>
    public IReadOnlyList<double> Values { get; private set; } = [];

    public void Push(double value)
    {
        _samples.Enqueue(value);
        while (_samples.Count > capacity) _samples.Dequeue();
        Values = [.. _samples];
    }

    public void Clear()
    {
        _samples.Clear();
        Values = [];
    }

    /// <summary>
    /// The top of a percentage chart of these samples: the smallest of 5, 10, 25, 50 and 100 that covers the highest, so a
    /// process using a fraction of a percent still draws a trend rather than a line along the floor.
    /// </summary>
    public double PercentCeiling()
    {
        var peak = _samples.Count > 0 ? _samples.Max() : 0;
        foreach (var ceiling in Ceilings)
            if (peak <= ceiling) return ceiling;
        return 100;
    }
}
