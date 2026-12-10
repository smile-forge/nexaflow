using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using Nexaflow.IO.Usb.Hid;

namespace Nexaflow.Features.UsbProbe.HidTools.Models;

/// <summary>
/// The input reports a monitor took in, kept for the list: each arrives from the reading thread and waits in a queue; a
/// drain on the UI thread moves what waited into <see cref="Rows"/>, newest first, in one batch — so a 1000 Hz mouse is a
/// few updates a second, not a thousand — and keeps the list short while <see cref="Total"/> counts every one.
/// </summary>
public sealed class HidReportFeed
{
    /// <summary>Reports the list keeps.</summary>
    public const int Shown = 300;

    readonly ConcurrentQueue<HidReport> _arrived = new();

    /// <summary>The newest reports first.</summary>
    public ObservableCollection<HidReportRow> Rows { get; } = [];

    /// <summary>Every report drained since the last clear.</summary>
    public int Total { get; private set; }

    /// <summary>A report arrived — on any thread.</summary>
    public void Arrive(HidReport report) => _arrived.Enqueue(report);

    /// <summary>Moves what arrived into the list; how many there were.</summary>
    public int Drain()
    {
        int added = 0;
        while (_arrived.TryDequeue(out var report))
        {
            Rows.Insert(0, new HidReportRow(report));
            added++;
        }
        while (Rows.Count > Shown) Rows.RemoveAt(Rows.Count - 1);
        Total += added;
        return added;
    }

    /// <summary>Forgets every report, listed or waiting.</summary>
    public void Clear()
    {
        _arrived.Clear();
        Rows.Clear();
        Total = 0;
    }
}
