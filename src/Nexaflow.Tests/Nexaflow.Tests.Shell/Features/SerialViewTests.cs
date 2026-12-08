using System.Reflection;
using System.Text;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Serial.Models;
using Nexaflow.Features.Serial.Services;
using Nexaflow.Features.Serial.ViewModels;
using Nexaflow.Features.Serial.Views;
using Nexaflow.IO.Common.Hardware;
using Nexaflow.Localization;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using NSubstitute;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The serial terminal as the Avalonia shell draws it, on the shell's own application and themes, against a port the test
/// plays the far end of: the settings are fixed while connected and Connect gives way to Disconnect; each setting's
/// drop-down shows words and sets the value behind them; a transcript line shows its text or its hex and its time as the
/// toggles say, its arrow in the colour of its direction; an empty transcript says what will fill it; and the line to send
/// sends on Enter and steps through the lines sent before on Up and Down.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("serial-ui")]
public class SerialViewTests
{
    private sealed class FarEnd : ISerialLink
    {
        public readonly List<byte[]> Written = [];
        public bool IsOpen { get; private set; }
        public bool Dtr { get; set; }
        public bool Rts { get; set; }
        public event Action<byte[]>? Received;
        public event Action<string>? Faulted;
        public void Open(string port, SerialSettings settings) => IsOpen = true;
        public void Close() => IsOpen = false;
        public Task WriteAsync(byte[] data, CancellationToken ct) { Written.Add(data); return Task.CompletedTask; }
        public void Send(string text) => Received?.Invoke(Encoding.UTF8.GetBytes(text));
        public void Unplug() => Faulted?.Invoke("gone");
        public void Dispose() => Close();
    }

    private static readonly string[] Controls =
    [
        "SerialView", "Serial_Port", "Serial_RefreshPorts", "Serial_Baud", "Serial_DataBits", "Serial_Parity", "Serial_StopBits",
        "Serial_Handshake", "Serial_Connect", "Serial_Dtr", "Serial_Rts", "Serial_Transcript", "Serial_SendText", "Serial_LineEnding",
        "Serial_SendHex", "Serial_Send", "Serial_ShowHex", "Serial_Times", "Serial_Clear", "Serial_Save", "Serial_Status", "Serial_ByteCounts",
    ];

    private static readonly string[] Settings = ["Serial_Port", "Serial_Baud", "Serial_DataBits", "Serial_Parity", "Serial_StopBits", "Serial_Handshake"];

    private static SerialViewModel Model(FarEnd device, IShellServices? shell = null)
    {
        if (shell is null)
        {
            shell = Substitute.For<IShellServices>();
            shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => { call.Arg<Action>()(); return Task.CompletedTask; });
            shell.ConfirmAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);
        }
        return new SerialViewModel(device, () => [new SerialPortInfo("COM3", "Bluetooth link", null), new SerialPortInfo("COM5", "USB Serial Device", null)],
                                   shell, "COM5");
    }

    private static (SerialView View, Window Window) Show(SerialViewModel model)
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var view = new SerialView(model);
        var window = new Window { Width = 1200, Height = 600, Content = view };
        window.Show();
        Settle(window);
        return (view, window);
    }

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static T Named<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => AutomationProperties.GetAutomationId(c) == automationId);

    private static HashSet<string> Shown(Control root) =>
        root.GetSelfAndVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    private static IBrush Token(Control view, string key) =>
        view.TryFindResource(key, view.ActualThemeVariant, out var found) && found is IBrush brush
            ? brush
            : throw new AssertFailedException($"the theme holds no brush '{key}'");

    private static IEnumerable<TextBlock> Blocks(Control view, string cls) =>
        Named<ListBox>(view, "Serial_Transcript").GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains(cls));

    [TestMethod]
    public void TheView_DrawsTheSerialPage() =>
        CollectionAssert.Contains(typeof(SerialView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(),
                                  typeof(SerialViewModel));

    [TestMethod]
    public void WhileConnected_TheSettingsAreFixed_AndDisconnectStandsInForConnect() => HeadlessShell.RunAsync(async () =>
    {
        var device = new FarEnd();
        using var model = Model(device);
        var (view, window) = Show(model);

        CollectionAssert.IsSubsetOf(Controls, Shown(view).ToArray(), "every control of the page is there, named");
        Assert.IsFalse(Shown(view).Contains("Serial_Disconnect"), "nothing to disconnect yet");
        Assert.IsTrue(Settings.All(id => Named<Control>(view, id).IsEffectivelyEnabled), "the line is set before connecting");
        Assert.IsFalse(Named<TextBox>(view, "Serial_SendText").IsEffectivelyEnabled, "nothing is sent before connecting");
        Assert.AreEqual("COM5 — USB Serial Device", Named<ComboBox>(view, "Serial_Port").SelectedItem is SerialPortInfo p ? p.DisplayName : null);

        await model.ConnectCommand.ExecuteAsync(null);
        Settle(window);

        var shown = Shown(view);
        Assert.IsTrue(shown.Contains("Serial_Disconnect") && !shown.Contains("Serial_Connect"), "Disconnect takes Connect's place");
        Assert.IsTrue(Settings.All(id => !Named<Control>(view, id).IsEffectivelyEnabled), "both ends must agree, so the line is fixed while connected");
        Assert.IsTrue(Named<TextBox>(view, "Serial_SendText").IsEffectivelyEnabled);
        Assert.IsTrue(view.GetVisualDescendants().OfType<Ellipse>().Single(e => e.Classes.Contains("link")).Classes.Contains("open"),
            "the status bar's light is lit while the port is open");
        window.Close();
    });

    [TestMethod]
    public void EachSettingsDropDown_ShowsWords_AndSetsTheValueBehindThem() => HeadlessShell.Run(() =>
    {
        using var model = Model(new FarEnd());
        var (view, window) = Show(model);

        var parity = Named<ComboBox>(view, "Serial_Parity");
        Assert.AreEqual(Str.Get("Serial.Parity.None"), ((SerialChoice)parity.SelectedItem!).Label, "the model's parity is the one shown");
        parity.SelectedItem = model.Parities.Single(c => c.Value.Equals(System.IO.Ports.Parity.Even));
        Settle(window);
        Assert.AreEqual(System.IO.Ports.Parity.Even, model.Parity, "a choice made sets the value behind its words");

        model.StopBits = System.IO.Ports.StopBits.Two;
        Settle(window);
        Assert.AreEqual("2", ((SerialChoice)Named<ComboBox>(view, "Serial_StopBits").SelectedItem!).Label, "and a value set elsewhere — the agent's — shows");

        Named<ComboBox>(view, "Serial_Baud").SelectedItem = 9600;
        Named<ComboBox>(view, "Serial_LineEnding").SelectedItem = model.LineEndings.Single(c => c.Value.Equals(SerialLineEnding.LF));
        Settle(window);
        Assert.AreEqual("9600 8E2", model.Settings.Summary);
        Assert.AreEqual(SerialLineEnding.LF, model.LineEnding);
        window.Close();
    });

    [TestMethod]
    public void ALine_ShowsItsTextOrItsHex_AndItsTime_AsTheTogglesSay_ItsArrowInItsDirectionsColour() => HeadlessShell.RunAsync(async () =>
    {
        var device = new FarEnd();
        using var model = Model(device);
        var (view, window) = Show(model);
        await model.ConnectCommand.ExecuteAsync(null);
        device.Send("OK\r\n");
        model.TakeIn();
        model.SendText = "AT";
        await model.SendCommand.ExecuteAsync(null);
        Settle(window);

        TextBlock Of(string cls, string text) => Blocks(view, cls).Single(t => t.Text == text);
        Assert.IsTrue(Of("text", "OK").IsEffectivelyVisible && !Of("hex", "4F 4B 0D 0A").IsEffectivelyVisible, "text, not hex, at first");
        Assert.IsTrue(Blocks(view, "time").All(t => t.IsEffectivelyVisible), "with times");

        Assert.AreSame(Token(view, "SuccessBrush"), Of("arrow", "←").Foreground, "what came in is green");
        Assert.AreSame(Token(view, "AccentBrush"), Of("arrow", "→").Foreground, "what went out is the accent");
        Assert.AreSame(Token(view, "TextMutedBrush"), Of("arrow", "·").Foreground, "the page's own notes are muted");

        model.ShowHex = true;
        model.ShowTimes = false;
        Settle(window);
        Assert.IsTrue(!Of("text", "OK").IsEffectivelyVisible && Of("hex", "4F 4B 0D 0A").IsEffectivelyVisible, "hex, not text");
        var note = Blocks(view, "text").Single(t => t.Classes.Contains("note"));
        Assert.IsTrue(note.IsEffectivelyVisible, "a note is words, and stays words in hex");
        Assert.IsTrue(Blocks(view, "time").All(t => !t.IsEffectivelyVisible), "without times");
        window.Close();
    });

    [TestMethod]
    public void AnEmptyTranscript_SaysWhatWillFillIt() => HeadlessShell.RunAsync(async () =>
    {
        var device = new FarEnd();
        using var model = Model(device);
        var (view, window) = Show(model);
        TextBlock Saying(string key) => view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == Str.Get(key));

        Assert.IsTrue(Saying("Serial.Transcript.Idle").IsEffectivelyVisible, "not connected: connect to see what the device says");
        Assert.IsFalse(Saying("Serial.Transcript.Waiting").IsEffectivelyVisible);

        await model.ConnectCommand.ExecuteAsync(null);
        model.ClearCommand.Execute(null);
        Settle(window);
        Assert.IsTrue(Saying("Serial.Transcript.Waiting").IsEffectivelyVisible, "connected, nothing yet: waiting for the device");

        device.Send("hello\n");
        model.TakeIn();
        Settle(window);
        Assert.IsFalse(Saying("Serial.Transcript.Waiting").IsEffectivelyVisible, "a line arrived");
        Assert.IsTrue(ListCopy.GetEnabled(Named<ListBox>(view, "Serial_Transcript")), "and its lines can be copied");
        window.Close();
    });

    [TestMethod]
    public void TheLineToSend_SendsOnEnter_AndStepsThroughWhatWasSentOnUpAndDown() => HeadlessShell.RunAsync(async () =>
    {
        var device = new FarEnd();
        using var model = Model(device);
        var (view, window) = Show(model);
        await model.ConnectCommand.ExecuteAsync(null);
        Settle(window);

        var box = Named<TextBox>(view, "Serial_SendText");
        Assert.IsTrue(box.KeyBindings.Any(k => k.Gesture.Key == Key.Enter && k.Command == model.SendCommand), "Enter sends");
        Assert.IsFalse(string.IsNullOrEmpty(box.PlaceholderText), "the empty line says how to use it");

        foreach (var line in new[] { "AT", "ATI" })
        {
            box.Text = line;
            Settle(window);
            await model.SendCommand.ExecuteAsync(null);
        }
        Assert.AreEqual(2, device.Written.Count);

        void Press(Key key) => box.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, Source = box });
        box.Text = "AT+";
        Settle(window);
        Press(Key.Up);
        Settle(window);
        Assert.AreEqual("ATI", box.Text, "Up: the newest line sent");
        Assert.AreEqual(3, box.CaretIndex, "with the caret at its end, to go on typing");
        Press(Key.Up);
        Press(Key.Up);
        Settle(window);
        Assert.AreEqual("AT", box.Text, "and no further than the oldest");
        Press(Key.Down);
        Press(Key.Down);
        Settle(window);
        Assert.AreEqual("AT+", box.Text, "Down past the newest: what was being typed");
        window.Close();
    });

    [TestMethod]
    public void TheView_HardCodesNoColour()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(System.IO.Path.Combine(root.FullName, "Nexaflow.slnx"))) root = root.Parent;
        Assert.IsNotNull(root, "the repository root is above the test output");

        foreach (var name in new[] { "SerialView.axaml", "SerialStyles.axaml" })
        {
            var xaml = File.ReadAllText(System.IO.Path.Combine(root.FullName, "src", "Nexaflow.Features", "Nexaflow.Features.Serial", "Views", name));
            Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch(xaml, @"=""#[0-9A-Fa-f]{6,8}"""),
                $"{name} must not hard-code a colour — see docs/theming.md");
        }
    }
}
