using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Engine.Printing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Visuals.Text.Painting;

namespace Nexaflow.Visuals.Text.Printing;

/// <summary>
/// A thread of its own that content is laid, painted and worked over on for anything but a printer: pictures of a document's sheets at the
/// size asked, and what a page draws. The engine lays on one thread, in the medium of that thread, so a document's paper is kept on this one —
/// off the window's — and asked of one request at a time, in the order asked; a request given up before its turn is never begun, and a page
/// waiting for what it draws waits here and nowhere else. One for each document a page shows, and let go of with it.
/// </summary>
public sealed class PaperThread : IDisposable
{
    private readonly BlockingCollection<Action> _work = new();

    /// <param name="name">What the thread is called, where a debugger shows it.</param>
    public PaperThread(string name)
    {
        var thread = new Thread(this.Run) { IsBackground = true, Name = name };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    /// <summary>
    /// Sheet <paramref name="sheet"/> of <paramref name="print"/>, counted from nought, laid for a sheet whose printable area is
    /// <paramref name="area"/> and painted <paramref name="scale"/> times its size on white paper; null where the area holds nothing to paint.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">There is no such sheet.</exception>
    public Task<BitmapSource?> PictureAsync(ContentPrint print, int sheet, LayoutSize area, double scale, CancellationToken ct) =>
        this.OnPaperAsync(() =>
        {
            using var sheets = print.Lay(area, WpfMedium.OnThisThread);
            var laid = sheets.SheetAsync(sheet, ct).AsTask().GetAwaiter().GetResult();

            ct.ThrowIfCancellationRequested();
            return WpfPainter.Painted(laid, new Rect(0, 0, area.Width, area.Height), scale, sheets.Ink.Brush(), Brushes.White);
        }, ct);

    /// <summary>
    /// Page <paramref name="page"/> of <paramref name="print"/>, counted from nought, as the engine works it over, whatever it draws arrived
    /// first (<see cref="ContentPrint.WorkedOver"/>) — for what wants what a page draws rather than a picture of it.
    /// </summary>
    public Task<ContentReading> WorkedOverAsync(ContentPrint print, int page, CancellationToken ct) =>
        this.OnPaperAsync(() => print.WorkedOver(page, WpfMedium.OnThisThread, ct), ct);

    /// <summary>Lets the thread go once what was asked of it before is done; anything asked after is given up.</summary>
    public void Dispose() => _work.CompleteAdding();

    /// <summary><paramref name="work"/> done on this thread in its turn — given up, where <paramref name="ct"/> was before its turn came.</summary>
    private Task<T> OnPaperAsync<T>(Func<T> work, CancellationToken ct)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);

        void Turn()
        {
            if (ct.IsCancellationRequested)
            {
                done.TrySetCanceled(ct);
                return;
            }

            try
            {
                done.TrySetResult(work());
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                done.TrySetCanceled(ct);
            }
            catch (Exception ex)
            {
                done.TrySetException(ex);
            }
        }

        // Asked once the thread is let go of, it is given up.
        try
        {
            _work.Add(Turn, CancellationToken.None);
        }
        catch (InvalidOperationException)
        {
            done.TrySetCanceled(CancellationToken.None);
        }

        return done.Task;
    }

    private void Run()
    {
        foreach (var turn in _work.GetConsumingEnumerable()) turn();
    }
}
