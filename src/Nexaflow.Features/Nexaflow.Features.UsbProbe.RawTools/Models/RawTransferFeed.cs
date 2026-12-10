using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using Nexaflow.IO.Usb.Raw;

namespace Nexaflow.Features.UsbProbe.RawTools.Models;

/// <summary>
/// The transfers a raw session recorded, kept for the list: each arrives from whatever thread made it and waits in a queue; a
/// drain on the UI thread moves what waited into <see cref="Rows"/>, newest first, in one batch — so a fast interrupt
/// endpoint is a few updates a second — keeping the list short while <see cref="Total"/> and <see cref="PacketsIn"/> count
/// every one.
/// </summary>
public sealed class RawTransferFeed
{
    /// <summary>Transfers the list keeps.</summary>
    public const int Shown = 500;

    readonly ConcurrentQueue<RawUsbTransfer> _arrived = new();

    /// <summary>The newest transfers first.</summary>
    public ObservableCollection<RawTransferRow> Rows { get; } = [];

    /// <summary>Every transfer drained since the last clear.</summary>
    public long Total { get; private set; }

    /// <summary>The endpoint reads among them that brought a packet.</summary>
    public long PacketsIn { get; private set; }

    /// <summary>A transfer was recorded — on any thread.</summary>
    public void Arrive(RawUsbTransfer transfer) => _arrived.Enqueue(transfer);

    /// <summary>Moves what arrived into the list; false when nothing had.</summary>
    public bool Drain()
    {
        var arrived = new List<RawUsbTransfer>();
        while (_arrived.TryDequeue(out var transfer)) arrived.Add(transfer);
        if (arrived.Count == 0) return false;
        Total += arrived.Count;
        PacketsIn += arrived.Count(t => t.Kind == RawUsbTransferKind.EndpointIn && t.Succeeded);
        foreach (var transfer in arrived.TakeLast(Shown)) Rows.Insert(0, new RawTransferRow(transfer));
        while (Rows.Count > Shown) Rows.RemoveAt(Rows.Count - 1);
        return true;
    }

    /// <summary>Forgets every transfer, listed or waiting.</summary>
    public void Clear()
    {
        _arrived.Clear();
        Rows.Clear();
        Total = PacketsIn = 0;
    }
}
