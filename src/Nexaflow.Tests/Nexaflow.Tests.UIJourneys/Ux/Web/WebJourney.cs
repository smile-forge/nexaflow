using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using Nexaflow.Tests.Features.UI;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// What a journey through a Web tab reads and types the way a person does: the address bar's text, an address typed into it, and the
/// rendered document's words.
/// </summary>
public abstract class WebJourney : OptionsOverlayJourney
{
    /// <summary>The address bar's current text.</summary>
    protected string Address() => WaitForId("Web_Address", 8)?.AsTextBox().Text ?? string.Empty;

    /// <summary>Puts the caret in the address bar by clicking it, and types <paramref name="text"/> over what is there.</summary>
    protected bool TypeInAddressBar(string text)
    {
        var box = WaitForId("Web_Address", 8);
        if (box is null) return false;
        box.Click();
        Wait.UntilInputIsProcessed();
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
        Keyboard.Type(text);
        Wait.UntilInputIsProcessed();
        // The app takes the keys as they come; the box reads the whole text once it has caught up.
        return WaitForFs(() => box.AsTextBox().Text == text, 5);
    }

    /// <summary>Waits for the rendered document to show <paramref name="heading"/>. WebView2 exposes the
    /// live document to UIA, so this is the real "what is on screen right now" probe.</summary>
    protected bool DocumentShows(string heading, int seconds = 15) => WaitForName(heading, seconds) is not null;
}
