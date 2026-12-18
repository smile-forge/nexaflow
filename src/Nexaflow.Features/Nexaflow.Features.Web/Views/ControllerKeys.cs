using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Nexaflow.Features.Web.Views;

/// <summary>A key pressed in the page that WebView2 offers its host first: its virtual-key code, and whether Alt was held.</summary>
internal readonly record struct BrowserKeyPress(uint VirtualKey, bool AltHeld);

/// <summary>
/// The keys pressed in the page that WebView2 offers its host before the page — its <c>AcceleratorKeyPressed</c>, raised while the
/// page has the focus for a key pressed with Ctrl or Alt held, or one that types no character (F6, Escape). A key the host takes is
/// kept from the page. Only first presses are passed on: a key held down and repeating is not.
/// <para>
/// The event is the controller's, and the WebView2 SDK wraps only the <c>ICoreWebView2</c> that <see cref="Avalonia.Controls.NativeWebView"/>
/// hands over, not its controller, so the part of <c>ICoreWebView2Controller</c> this needs is declared here as WebView2.h lays it
/// out, with the event's handler and arguments.
/// </para>
/// </summary>
internal sealed partial class ControllerKeys : IDisposable
{
    private const int KeyDown       = 0;   // COREWEBVIEW2_KEY_EVENT_KIND_KEY_DOWN
    private const int SystemKeyDown = 2;   // COREWEBVIEW2_KEY_EVENT_KIND_SYSTEM_KEY_DOWN: pressed with Alt held
    private const int WasDownBit    = 1 << 30;

    private static readonly StrategyBasedComWrappers Wrappers = new();

    private readonly ICoreWebView2Controller _controller;
    private readonly long _token;

    private ControllerKeys(ICoreWebView2Controller controller, Func<BrowserKeyPress, bool> pressed)
    {
        _controller = controller;
        _controller.add_AcceleratorKeyPressed(new PressHandler(pressed), out _token);
    }

    /// <summary>
    /// Hears the keys offered by the controller at <paramref name="controller"/> — an <c>ICoreWebView2Controller</c> — handing each
    /// first press to <paramref name="pressed"/>, which returns true to take it from the page. Null when there is no controller to hear.
    /// </summary>
    public static ControllerKeys? Hear(nint controller, Func<BrowserKeyPress, bool> pressed)
    {
        if (controller == 0) return null;
        try
        {
            var wrapped = (ICoreWebView2Controller)Wrappers.GetOrCreateObjectForComInstance(controller, CreateObjectFlags.None);
            return new ControllerKeys(wrapped, pressed);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        try { _controller.remove_AcceleratorKeyPressed(_token); }
        catch (COMException) { /* the browser went first */ }
    }

    [GeneratedComClass]
    private sealed partial class PressHandler(Func<BrowserKeyPress, bool> pressed) : ICoreWebView2AcceleratorKeyPressedEventHandler
    {
        public void Invoke(nint sender, ICoreWebView2AcceleratorKeyPressedEventArgs args)
        {
            var kind = args.get_KeyEventKind();
            if (kind is not (KeyDown or SystemKeyDown) || (args.get_KeyEventLParam() & WasDownBit) != 0) return;

            if (pressed(new BrowserKeyPress(args.get_VirtualKey(), AltHeld: kind == SystemKeyDown)))
                args.put_Handled(1);
        }
    }

    /// <summary>
    /// <c>ICoreWebView2Controller</c>, as far as <c>remove_AcceleratorKeyPressed</c>. A COM interface is laid out by the order of its
    /// methods, so the ones before are declared in WebView2.h's order; this never calls them, so their parameters are left off.
    /// </summary>
    [GeneratedComInterface, Guid("4D00C0D1-9434-4EB6-8078-8697A560334F")]
    internal partial interface ICoreWebView2Controller
    {
        void get_IsVisible();
        void put_IsVisible();
        void get_Bounds();
        void put_Bounds();
        void get_ZoomFactor();
        void put_ZoomFactor();
        void add_ZoomFactorChanged();
        void remove_ZoomFactorChanged();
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
