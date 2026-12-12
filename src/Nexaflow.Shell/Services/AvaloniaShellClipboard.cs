using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Threading;

using Nexaflow.Interaction;
using Nexaflow.Shell.Platform;
using Nexaflow.Visuals.Avalonia.Common.Dropping;

namespace Nexaflow.Shell.Services;

/// <summary>
/// The shell's <see cref="IShellClipboard"/> on Avalonia: the system clipboard, read through <see cref="DataTransferPayload"/> and
/// written through <see cref="PayloadTransfer"/>, on the UI thread, through the window the user last worked in — Avalonia reaches
/// the clipboard through a window.
/// <para>
/// What it holds is read again whenever the clipboard says it changed (<see cref="IClipboardWatch"/>), so <see cref="Kinds"/> never
/// opens it. A clipboard another application holds open is tried again a few times, a moment apart, before a read gives nothing or a
/// write says it failed.
/// </para>
/// </summary>
internal sealed class AvaloniaShellClipboard : IShellClipboard, IDisposable
{
    /// <summary>How long to wait before each further try at a clipboard another application holds open.</summary>
    private static readonly TimeSpan[] Retries =
        [TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(40), TimeSpan.FromMilliseconds(120), TimeSpan.FromMilliseconds(300)];

    private static readonly IReadOnlySet<string> Nothing = new HashSet<string>(StringComparer.Ordinal);
    private static readonly string[] Announced = [.. DragKinds.Shared, DragKinds.FilesCut];

    private readonly Func<TopLevel?> _window;
    private readonly IClipboardWatch _watch;
    private IReadOnlySet<string> _kinds = Nothing;

    private readonly Lock _gate = new();
    private Task _written = Task.CompletedTask;

    /// <param name="window">The window whose clipboard is used: the one last active, or any open; null while none is open.</param>
    /// <param name="watch">Says when the clipboard changed.</param>
    public AvaloniaShellClipboard(Func<TopLevel?> window, IClipboardWatch watch)
    {
        _window = window;
        _watch  = watch;
        _watch.Changed += OnChanged;
    }

    public IReadOnlySet<string> Kinds => _kinds;

    public event EventHandler? KindsChanged;

    /// <summary>Reads what the clipboard holds now: when a window first opens, the clipboard it can reach has been filled
    /// meanwhile.</summary>
    public void Refresh() => _ = RefreshAsync();

    public async Task<IDragPayload> ReadAsync(IReadOnlyCollection<string> kinds, CancellationToken ct = default)
    {
        // What a write asked for before the read put there is what it reads.
        await Written.WaitAsync(ct);
        return await OnClipboardAsync<IDragPayload>(async clipboard =>
            await clipboard.TryGetDataAsync() is { } data
                ? await DataTransferPayload.ReadAsync(data, kinds)
                : ComposedPayload.Empty,
            ComposedPayload.Empty, ct);
    }

    public Task<bool> WriteAsync(IDragPayload payload, CancellationToken ct = default)
        => WriteAsync(_ => Task.FromResult<IDragPayload?>(payload), ct);

    public async Task<bool> WriteAsync(Func<CancellationToken, Task<IDragPayload?>> compose, CancellationToken ct = default)
    {
        var made = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task before;
        lock (_gate)
        {
            before = _written;
            _written = made.Task;
        }

        try
        {
            // Made while the writes before it finish, and written after them, so the clipboard ends holding the last one asked for.
            var payload = await compose(ct);
            await before;
            return payload is not null && await OnClipboardAsync(async clipboard =>
            {
                if (_window()?.StorageProvider is not { } storage) return false;
                await clipboard.SetDataAsync(await PayloadTransfer.FromAsync(payload, storage));
                await clipboard.FlushAsync();
                Hold(KindsOf(payload));
                return true;
            }, false, ct);
        }
        finally
        {
            made.SetResult();
        }
    }

    public Task Written
    {
        get
        {
            lock (_gate) return _written;
        }
    }

    public Task<bool> ClearAsync(CancellationToken ct = default)
        => OnClipboardAsync(async clipboard =>
        {
            await clipboard.ClearAsync();
            Hold(Nothing);
            return true;
        }, false, ct);

    public void Dispose()
    {
        _watch.Changed -= OnChanged;
        _watch.Dispose();
    }

    private void OnChanged(object? sender, EventArgs e) => _ = RefreshAsync();

    /// <summary>Reads what the clipboard holds now; a clipboard that stays busy keeps what was last known.</summary>
    private Task<bool> RefreshAsync()
        => OnClipboardAsync(async clipboard =>
        {
            if (await clipboard.TryGetDataAsync() is not { } data) { Hold(Nothing); return true; }
            using var held = await DataTransferPayload.ReadAsync(data, Announced);
            Hold(KindsOf(held));
            return true;
        }, false, CancellationToken.None);

    private static IReadOnlySet<string> KindsOf(IDragPayload payload)
        => Announced.Where(payload.Contains).ToHashSet(StringComparer.Ordinal);

    /// <summary>On the UI thread: what it holds is <paramref name="kinds"/>, told if that is news.</summary>
    private void Hold(IReadOnlySet<string> kinds)
    {
        if (_kinds.SetEquals(kinds)) return;
        _kinds = kinds;
        KindsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Runs <paramref name="use"/> on the UI thread with the clipboard, again a moment later while another application holds it
    /// open, and <paramref name="busy"/> once it has held it open throughout — or at once while no window can reach it.
    /// </summary>
    private async Task<T> OnClipboardAsync<T>(Func<IClipboard, Task<T>> use, T busy, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            var (done, value) = await Dispatcher.UIThread.InvokeAsync(async () =>
            {
                if (_window()?.Clipboard is not { } clipboard) return (true, busy);
                try { return (true, await use(clipboard)); }
                catch (ExternalException) { return (false, busy); }
            }, DispatcherPriority.Normal);

            if (done) return value;
            if (attempt == Retries.Length) return busy;
            await Task.Delay(Retries[attempt], ct);
        }
    }
}
