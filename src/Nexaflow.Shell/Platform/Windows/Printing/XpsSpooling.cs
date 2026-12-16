using System.Runtime.InteropServices;
using System.Runtime.Versioning;

using Nexaflow.Visuals.Avalonia.Text.Printing;

namespace Nexaflow.Shell.Platform.Windows.Printing;

/// <summary>
/// One print job in Windows' spooler, through the XPS Print API, which takes an XPS document as the bytes it is and asks nothing of the reader:
/// started with the ticket that says how it prints, then written as its document is written (<see cref="Document"/>) — straight into the
/// spooler, so nothing of a long document is held on its way there — and finished once the document is, waiting for the spooler to say it has
/// the job.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class XpsSpooling : IPrintJob
{
    private readonly EventWaitHandle _completed;
    private readonly Native.IXpsPrintJob _job;
    private readonly Native.IXpsPrintJobStream _document;

    private XpsSpooling(EventWaitHandle completed, Native.IXpsPrintJob job, Native.IXpsPrintJobStream document)
    {
        _completed = completed;
        _job = job;
        _document = document;
        Document = new JobStream(document);
    }

    /// <summary>Where the job's XPS document is written; closed by <see cref="FinishAsync"/>.</summary>
    public Stream Document { get; }

    /// <summary>A job on <paramref name="printer"/> called <paramref name="job"/>, its ticket handed over, waiting for its document.</summary>
    public static XpsSpooling Start(string printer, string job, byte[] ticket)
    {
        var completed = new EventWaitHandle(false, EventResetMode.ManualReset);
        try
        {
            Check(Native.StartXpsPrintJob(printer, job, null, IntPtr.Zero, completed.SafeWaitHandle.DangerousGetHandle(), null, 0,
                                          out var spooled, out var document, out var ticketStream));
            try
            {
                Check(ticketStream.Write(ticket, (uint)ticket.Length, out _));
                Check(ticketStream.Close());
            }
            finally
            {
                Marshal.ReleaseComObject(ticketStream);
            }

            return new XpsSpooling(completed, spooled, document);
        }
        catch
        {
            completed.Dispose();
            throw;
        }
    }

    /// <summary>
    /// The document closed, which is how the spooler knows it has all of it, and the job waited for — cancelled where the print is abandoned
    /// meanwhile. Throws where the spooler failed it.
    /// </summary>
    public async Task FinishAsync(CancellationToken ct)
    {
        Check(_document.Close());

        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiting = ThreadPool.RegisterWaitForSingleObject(_completed, (_, _) => done.TrySetResult(), null, Timeout.Infinite, true);
        await using (ct.Register(() => _job.Cancel()))
        {
            await done.Task;
        }

        waiting.Unregister(null);

        Check(_job.GetJobStatus(out var status));
        if (status.CompletionStatus == Native.Failed) Marshal.ThrowExceptionForHR(status.Error);
        if (status.CompletionStatus == Native.Cancelled) throw new OperationCanceledException(ct);
    }

    /// <summary>The job abandoned, where it was never finished.</summary>
    public void Dispose()
    {
        if (!_completed.WaitOne(0)) _job.Cancel();

        Marshal.ReleaseComObject(_document);
        Marshal.ReleaseComObject(_job);
        _completed.Dispose();
    }

    private static void Check(int result)
    {
        if (result < 0) Marshal.ThrowExceptionForHR(result);
    }

    /// <summary>The job's document stream as a .NET stream Skia writes into: forward only, written and never read.</summary>
    private sealed class JobStream(Native.IXpsPrintJobStream stream) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Write(byte[] buffer, int offset, int count)
        {
            var piece = offset == 0 && count == buffer.Length ? buffer : buffer.AsSpan(offset, count).ToArray();
            Check(stream.Write(piece, (uint)count, out _));
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    private static class Native
    {
        /// <summary><c>XPS_JOB_CANCELLED</c> and <c>XPS_JOB_FAILED</c>: how a job the spooler took ended, where it did not complete.</summary>
        public const int Cancelled = 2, Failed = 3;

        [StructLayout(LayoutKind.Sequential)]
        public struct JobStatus
        {
            public uint JobId;
            public int CurrentDocument;
            public int CurrentPage;
            public int CurrentPageTotal;
            public int CompletionStatus;
            public int Error;
        }

        [ComImport, Guid("7a77dc5f-45d6-4dff-9307-d8cb846347ca"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IXpsPrintJobStream
        {
            [PreserveSig] int Read([Out] byte[] buffer, uint count, out uint read);
            [PreserveSig] int Write([In] byte[] buffer, uint count, out uint written);
            [PreserveSig] int Close();
        }

        [ComImport, Guid("5ab89b06-8194-425f-ab3b-d7a96e350161"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IXpsPrintJob
        {
            [PreserveSig] int Cancel();
            [PreserveSig] int GetJobStatus(out JobStatus status);
        }

        [DllImport("XpsPrint.dll", CharSet = CharSet.Unicode)]
        public static extern int StartXpsPrintJob(string printer, string job, string? outputFile, IntPtr progress, IntPtr completion, byte[]? pages, uint pageCount,
                                                  out IXpsPrintJob spooled, out IXpsPrintJobStream document, out IXpsPrintJobStream ticket);
    }
}
