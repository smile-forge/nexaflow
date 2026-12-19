using System.Runtime.InteropServices;

using Microsoft.Web.WebView2.Core;

using Nexaflow.Features.Web.Model;

namespace Nexaflow.Features.Web.Views;

/// <summary>
/// A download a page has begun, as WebView2 raises it: held by a deferral, and marked handled so WebView2's own download window never
/// opens, until it is told where the file goes or that it is not wanted. Either answer is given once.
/// </summary>
internal sealed class NewWebDownload : IWebDownloadRequest
{
    private readonly CoreWebView2DownloadStartingEventArgs _args;
    private readonly CoreWebView2Deferral _deferral;
    private bool _settled;

    public NewWebDownload(CoreWebView2DownloadStartingEventArgs args)
    {
        _args     = args;
        _deferral = args.GetDeferral();
        args.Handled = true;

        var operation = args.DownloadOperation;
        Source        = Uri.TryCreate(operation.Uri, UriKind.Absolute, out var source) ? source : WebAddresses.Blank;
        SuggestedName = Path.GetFileName(args.ResultFilePath);
        TotalBytes    = operation.TotalBytesToReceive is { } total ? (long)total : null;
    }

    public Uri Source { get; }
    public string SuggestedName { get; }
    public long? TotalBytes { get; }

    public IWebDownloadTransfer SaveTo(string path)
    {
        var transfer = new DownloadTransfer(_args.DownloadOperation);
        if (!_settled) _args.ResultFilePath = path;
        Settle();
        return transfer;
    }

    public void Decline()
    {
        if (_settled) return;
        _args.Cancel = true;
        Settle();
    }

    private void Settle()
    {
        if (_settled) return;
        _settled = true;
        _deferral.Complete();
    }

    /// <summary>The download as WebView2 runs it: what has come, and how it ended.</summary>
    private sealed class DownloadTransfer : IWebDownloadTransfer
    {
        private readonly CoreWebView2DownloadOperation _operation;
        private long _received;

        public DownloadTransfer(CoreWebView2DownloadOperation operation)
        {
            _operation = operation;
            _operation.BytesReceivedChanged += OnChanged;
            _operation.StateChanged         += OnChanged;
        }

        public long Received
        {
            get
            {
                try { return _received = _operation.BytesReceived; }
                catch (COMException) { return _received; }
            }
        }

        public long? Total => _operation.TotalBytesToReceive is { } total ? (long)total : null;

        public WebDownloadState State => _operation.State switch
        {
            CoreWebView2DownloadState.InProgress => WebDownloadState.Running,
            CoreWebView2DownloadState.Completed  => WebDownloadState.Done,
            _ => _operation.InterruptReason is CoreWebView2DownloadInterruptReason.UserCanceled
                ? WebDownloadState.Cancelled
                : WebDownloadState.Failed,
        };

        public event Action? Changed;

        public void Cancel()
        {
            try { _operation.Cancel(); }
            catch (COMException) { /* it had ended */ }
        }

        private void OnChanged(object? sender, object e)
        {
            Changed?.Invoke();
            if (_operation.State == CoreWebView2DownloadState.InProgress) return;
            _operation.BytesReceivedChanged -= OnChanged;
            _operation.StateChanged         -= OnChanged;
        }
    }
}
