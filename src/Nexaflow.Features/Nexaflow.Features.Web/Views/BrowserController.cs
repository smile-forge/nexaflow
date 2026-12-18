using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Nexaflow.Features.Web.Views;

/// <summary>A key pressed in the page that WebView2 offers its host first: its virtual-key code, and its key message's lParam.</summary>
internal readonly record struct BrowserKeyPress(uint VirtualKey, int KeyData);

/// <summary>
/// What WebView2's controller holds of the browser: the keys pressed in the page, offered to the host before the page — its
/// <c>AcceleratorKeyPressed</c>, raised while the page has the focus for a key pressed with Ctrl or Alt held, or one that types no
/// character (F5, Escape, PageDown) — and the page's zoom, which Ctrl+wheel and Ctrl+plus also change from inside the page. A key the
/// host takes is kept from the page.
/// <para>
/// The WebView2 SDK wraps only the <c>ICoreWebView2</c> that <see cref="Avalonia.Controls.NativeWebView"/> hands over, not its
/// controller, so the part of <c>ICoreWebView2Controller</c> this needs is declared here as WebView2.h lays it out, with its events'
/// handlers and arguments.
/// </para>
/// </summary>
internal sealed partial class BrowserController : IDisposable
{
    private const int KeyDown       = 0;   // COREWEBVIEW2_KEY_EVENT_KIND_KEY_DOWN
    private const int SystemKeyDown = 2;   // COREWEBVIEW2_KEY_EVENT_KIND_SYSTEM_KEY_DOWN: pressed with Alt held

    private static readonly StrategyBasedComWrappers Wrappers = new();

    private readonly ICoreWebView2Controller _controller;
    private readonly long _keysToken;
    private readonly long _zoomToken;

    private BrowserController(ICoreWebView2Controller controller, Func<BrowserKeyPress, bool> pressed, Action<double> zoomed)
    {
        _controller = controller;
        _controller.add_AcceleratorKeyPressed(new PressHandler(pressed), out _keysToken);
        _controller.add_ZoomFactorChanged(new ZoomHandler(controller, zoomed), out _zoomToken);
    }

    /// <summary>
    /// Takes the controller at <paramref name="controller"/> — an <c>ICoreWebView2Controller</c> — handing each key pressed down to
    /// <paramref name="pressed"/>, which returns true to take it from the page, and each change of zoom to <paramref name="zoomed"/>.
    /// Null when there is no controller to take.
    /// </summary>
    public static BrowserController? Take(nint controller, Func<BrowserKeyPress, bool> pressed, Action<double> zoomed)
    {
        if (controller == 0) return null;
        try
        {
            var wrapped = (ICoreWebView2Controller)Wrappers.GetOrCreateObjectForComInstance(controller, CreateObjectFlags.None);
            return new BrowserController(wrapped, pressed, zoomed);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    /// <summary>The page's zoom, 1 drawing it at its own size.</summary>
    public double Zoom
    {
        get
        {
            try { return _controller.get_ZoomFactor(); }
            catch (COMException) { return 1; }
        }
        set
        {
            try { _controller.put_ZoomFactor(value); }
            catch (COMException) { /* the browser went first */ }
        }
    }

    public void Dispose()
    {
        try
        {
            _controller.remove_AcceleratorKeyPressed(_keysToken);
            _controller.remove_ZoomFactorChanged(_zoomToken);
        }
        catch (COMException) { /* the browser went first */ }
    }

    [GeneratedComClass]
    private sealed partial class PressHandler(Func<BrowserKeyPress, bool> pressed) : ICoreWebView2AcceleratorKeyPressedEventHandler
    {
        public void Invoke(nint sender, ICoreWebView2AcceleratorKeyPressedEventArgs args)
        {
            if (args.get_KeyEventKind() is not (KeyDown or SystemKeyDown)) return;
            if (pressed(new BrowserKeyPress(args.get_VirtualKey(), args.get_KeyEventLParam()))) args.put_Handled(1);
        }
    }

    [GeneratedComClass]
    private sealed partial class ZoomHandler(ICoreWebView2Controller controller, Action<double> zoomed) : ICoreWebView2ZoomFactorChangedEventHandler
    {
        public void Invoke(nint sender, nint args)
        {
            double factor;
            try { factor = controller.get_ZoomFactor(); }
            catch (COMException) { return; }
            zoomed(factor);
        }
    }

    /// <summary>
    /// <c>ICoreWebView2Controller</c>, as far as <c>remove_AcceleratorKeyPressed</c>. A COM interface is laid out by the order of its
    /// methods, so those before are declared in WebView2.h's order; the ones never called are left without their parameters.
    /// </summary>
    [GeneratedComInterface, Guid("4D00C0D1-9434-4EB6-8078-8697A560334F")]
    internal partial interface ICoreWebView2Controller
    {
        void get_IsVisible();
        void put_IsVisible();
        void get_Bounds();
        void put_Bounds();
        double get_ZoomFactor();
        void put_ZoomFactor(double zoomFactor);
        void add_ZoomFactorChanged(ICoreWebView2ZoomFactorChangedEventHandler handler, out long token);
        void remove_ZoomFactorChanged(long token);
        void SetBoundsAndZoomFactor();
        void MoveFocus();
        void add_MoveFocusRequested();
        void remove_MoveFocusRequested();
        void add_GotFocus();
        void remove_GotFocus();
        void add_LostFocus();
        void remove_LostFocus();
        void add_AcceleratorKeyPressed(ICoreWebView2AcceleratorKeyPressedEventHandler handler, out long token);
        void remove_AcceleratorKeyPressed(long token);
    }

    [GeneratedComInterface, Guid("B52D71D6-C4DF-4543-A90C-64A3E60F38CB")]
    internal partial interface ICoreWebView2ZoomFactorChangedEventHandler
    {
        void Invoke(nint sender, nint args);
    }

    [GeneratedComInterface, Guid("B29C7E28-FA79-41A8-8E44-65811C76DCB2")]
    internal partial interface ICoreWebView2AcceleratorKeyPressedEventHandler
    {
        void Invoke(nint sender, ICoreWebView2AcceleratorKeyPressedEventArgs args);
    }

    [GeneratedComInterface, Guid("9F760F8A-FB79-42BE-9990-7B56900FA9C7")]
    internal partial interface ICoreWebView2AcceleratorKeyPressedEventArgs
    {
        int get_KeyEventKind();
        uint get_VirtualKey();
        int get_KeyEventLParam();
        void get_PhysicalKeyStatus();
        int get_Handled();
        void put_Handled(int handled);
    }
}
