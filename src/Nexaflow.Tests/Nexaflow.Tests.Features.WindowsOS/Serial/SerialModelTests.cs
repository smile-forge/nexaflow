using System.Text;
using Nexaflow.Features.Common;
using Nexaflow.Features.Serial.Models;
using Nexaflow.Features.Serial.Services;
using Nexaflow.Features.Serial.ViewModels;
using Nexaflow.IO.Common.Hardware;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Serial;

/// <summary>
/// What the serial page keeps that no view needs: the lines sent before, stepped through as a terminal's history is; the
/// transcript's bounds; and the port list, listed again in place so the port a tab is about stays chosen.
/// </summary>
[TestClass]
[CoversNode("serial-ui")]
public class SerialModelTests
{
    [TestMethod]
    public void History_StepsBackToTheOldest_AndForwardToWhatWasBeingTyped()
    {
        var history = new SerialSendHistory();
        Assert.IsNull(history.Older("x"), "nothing sent, nothing to recall");

        history.Remember("AT");
        history.Remember("ATI");
        history.Remember("ATI");
        CollectionAssert.AreEqual(new[] { "AT", "ATI" }, history.Lines.ToArray(), "a line sent twice running is kept once");

        Assert.AreEqual("ATI", history.Older("AT+C"));
        Assert.AreEqual("AT", history.Older("ATI"));
        Assert.IsNull(history.Older("AT"), "the oldest is as far as it goes");
        Assert.AreEqual("ATI", history.Newer());
        Assert.AreEqual("AT+C", history.Newer(), "past the newest: what was being typed before stepping back");
        Assert.IsNull(history.Newer(), "and no further");

        history.Remember("ATZ");
        Assert.AreEqual("ATZ", history.Older(""), "a send starts the stepping again from the newest");
    }

    [TestMethod]
    public void History_KeepsItsNewestHundredLines()
    {
        var history = new SerialSendHistory();
        for (int i = 0; i < SerialSendHistory.MostLines + 5; i++) history.Remember($"line {i}");
        Assert.AreEqual(SerialSendHistory.MostLines, history.Lines.Count);
        Assert.AreEqual("line 5", history.Lines[0], "the oldest go first");
    }

    [TestMethod]
    public void Transcript_KeepsItsNewestLines()
    {
        var transcript = new SerialTranscript();
        for (int i = 0; i <= SerialTranscript.MostLines; i++) transcript.Note($"note {i}");
        Assert.AreEqual(SerialTranscript.MostLines, transcript.Lines.Count);
        Assert.AreEqual("note 1", transcript.Lines[0].Text, "the oldest line goes to make room");

        transcript.Sent(DateTimeOffset.Now, "AT\r\n"u8);
        StringAssert.EndsWith(transcript.Text(1, withHex: true).TrimEnd(), "41 54 0D 0A", "a line sent is written with its hex beneath when asked");
    }

    [TestMethod]
    public void ListingThePortsAgain_KeepsTheChosenPort_EvenWhileItIsUnplugged()
    {
        var shell = Substitute.For<IShellServices>();
        var link = Substitute.For<ISerialLink>();
        List<SerialPortInfo> machine = [new("COM3", "Bluetooth link", null), new("COM5", "USB Serial Device", null)];
        using var vm = new SerialViewModel(link, () => machine, shell, "COM5");
        var chosen = vm.SelectedPort;
        int changed = 0;
        vm.PortChanged += () => changed++;

        machine = [new("COM5", "USB Serial Device", null), new("COM7", "Arduino Uno", null)];
        vm.RefreshPortsCommand.Execute(null);
        CollectionAssert.AreEqual(new[] { "COM5", "COM7" }, vm.Ports.Select(p => p.Name).ToArray(), "listed as the machine now has them");
        Assert.AreSame(chosen, vm.SelectedPort, "the chosen port keeps its row, so it stays chosen");

        machine = [new("COM7", "Arduino Uno", null)];
        vm.RefreshPortsCommand.Execute(null);
        CollectionAssert.AreEqual(new[] { "COM7", "COM5" }, vm.Ports.Select(p => p.Name).ToArray(), "unplugged, it is still the port this tab is about");
        Assert.AreSame(chosen, vm.SelectedPort);
        Assert.AreEqual(0, changed, "and the tab is never re-titled for it");
    }

    [TestMethod]
    public void APortTheMachineDoesNotList_IsListed_SoItCanBeShownChosen()
    {
        using var vm = new SerialViewModel(Substitute.For<ISerialLink>(), () => [new SerialPortInfo("COM3", null, null)],
                                           Substitute.For<IShellServices>(), "com9");
        Assert.AreEqual("COM9", vm.SelectedPort!.Name);
        CollectionAssert.Contains(vm.Ports.ToArray(), vm.SelectedPort, "a drop-down shows only what it lists");
    }
}
