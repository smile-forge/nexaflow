using System.Text.Json.Nodes;

using Nexaflow.Features.Serial.ViewModels;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the serial terminal, over two made-up ports and a far end that is a test's (<see cref="FakeSerialEnd"/>):
/// opening is what that end was opened with, sending is what was written to it. No port of this computer is opened.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("serial-ai")]
public class SerialAgentTests
{
    private static void OnUi(Func<OpenedPage, FakeSerialEnd, DoubledShell, Task> body)
    {
        var end = new FakeSerialEnd();
        var shell = new DoubledShell();
        AgentTest.OnUi(PageSamples.SerialTerminal(end, shell), page => body(page, end, shell));
    }

    private static SerialViewModel Model(OpenedPage page) => (SerialViewModel)page.ViewModel;

    private static string Hex(FakeSerialEnd end, int write) => Convert.ToHexString(end.Written[write]);

    [TestMethod]
    [AgentCovers("context:Serial")]
    public void TheModelIsToldThePortAndWhetherItIsOpen() => OnUi(async (page, _, _) =>
    {
        var asked = await page.AskAsync("What is connected?", ModelPlays.Answering("Nothing yet."));

        StringAssert.Contains(asked.Instructions(), page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(page.Context, "COM7");

        var closed = page.Context;
        await page.CalledAsync("serial_connect");

        Assert.AreNotEqual(closed, page.Context);
        StringAssert.Contains(page.Context, "115200");
    });

    [TestMethod]
    [AgentCovers("tool:Serial/serial_ports")]
    public void SerialPorts_NamesEachPortAndItsDevice() => OnUi(async (page, _, _) =>
    {
        var run = await page.CalledAsync("serial_ports");

        run.AssertCalledOnce("serial_ports");
        StringAssert.Contains(run.AnswerToStep(0), "COM7");
        StringAssert.Contains(run.AnswerToStep(0), "Contoso bridge");
        StringAssert.Contains(run.AnswerToStep(0), "COM9");
    });

    [TestMethod]
    [AgentCovers("tool:Serial/serial_connect")]
    public void SerialConnect_AsksFirst_AndOpensWithTheSettingsGiven() => OnUi(async (page, end, _) =>
    {
        var arguments = new JsonObject { ["baud"] = 9600, ["parity"] = "even", ["stop_bits"] = "2" };
        var declined = await page.CalledAsync("serial_connect", (JsonObject)arguments.DeepClone(), approver: AgentTest.Declining());
        Assert.AreEqual(1, declined.Approver.BatchRequests);
        Assert.AreEqual(0, end.Openings.Count);

        var run = await page.CalledAsync("serial_connect", arguments);

        run.AssertCalledOnce("serial_connect");
        var (port, settings) = end.Openings.Single();
        Assert.AreEqual(("COM7", 9600, "Even", "Two"), (port, settings.BaudRate, settings.Parity.ToString(), settings.StopBits.ToString()));
    });

    [TestMethod]
    [AgentCovers("tool:Serial/serial_connect")]
    public void SerialConnect_DoesNotSayItChangedAPortThatIsAlreadyOpen() => OnUi(async (page, end, _) =>
    {
        await page.CalledAsync("serial_connect");

        var again = await page.CalledAsync("serial_connect", new JsonObject { ["baud"] = 9600 });

        StringAssert.Contains(again.AnswerToStep(0), "already open");
        Assert.AreEqual(115200, Model(page).BaudRate, "the page still shows what the port is open with");
        Assert.AreEqual(1, end.Openings.Count);
    });

    [TestMethod]
    [AgentCovers("tool:Serial/serial_connect")]
    public void SerialConnect_RefusesASettingItDoesNotKnow_AndSaysWhenThePortIsHeld() => OnUi(async (page, end, _) =>
    {
        var parity = await page.CalledAsync("serial_connect", new JsonObject { ["parity"] = "sometimes" });
        var stop = await page.CalledAsync("serial_connect", new JsonObject { ["stop_bits"] = "3" });

        StringAssert.Contains(parity.AnswerToStep(0), "Unknown parity 'sometimes'");
        StringAssert.Contains(stop.AnswerToStep(0), "Unknown stop bits '3'");
        Assert.AreEqual(0, end.Openings.Count);

        end.Held = true;
        var held = await page.CalledAsync("serial_connect");

        StringAssert.Contains(held.AnswerToStep(0), "COM7");
        Assert.IsFalse(Model(page).IsConnected);
    });

    [TestMethod]
    [AgentCovers("tool:Serial/serial_send")]
    public void SerialSend_AsksFirst_WritesTheLine_AndAnswersTheReply() => OnUi(async (page, end, _) =>
    {
        var closed = await page.CalledAsync("serial_send", new JsonObject { ["text"] = "AT" });
        StringAssert.Contains(closed.AnswerToStep(0), "is not connected");

        await page.CalledAsync("serial_connect");
        var declined = await page.CalledAsync("serial_send", new JsonObject { ["text"] = "AT" }, approver: AgentTest.Declining());
        Assert.AreEqual(1, declined.Approver.BatchRequests);
        Assert.AreEqual(0, end.Written.Count);

        end.Replies = "OK\r\n";
        var run = await page.CalledAsync("serial_send", new JsonObject { ["text"] = "AT", ["wait_ms"] = 1 });

        run.AssertCalledOnce("serial_send");
        Assert.AreEqual("41540D0A", Hex(end, 0));
        StringAssert.Contains(run.AnswerToStep(0), "OK");

        var ending = await page.CalledAsync("serial_send", new JsonObject { ["text"] = "AT", ["line_ending"] = "tab" });
        StringAssert.Contains(ending.AnswerToStep(0), "Unknown line ending 'tab'");
        Assert.AreEqual(1, end.Written.Count);
    });

    [TestMethod]
    [AgentCovers("tool:Serial/serial_read")]
    public void SerialRead_GivesTheEndOfTheTranscript() => OnUi(async (page, end, _) =>
    {
        await page.CalledAsync("serial_connect");
        end.Arrive("boot complete\r\n");
        Model(page).TakeIn();

        var run = await page.CalledAsync("serial_read", new JsonObject { ["hex"] = true });

        run.AssertCalledOnce("serial_read");
        Assert.AreEqual(0, run.Approver.BatchRequests);
        StringAssert.Contains(run.AnswerToStep(0), "boot complete");
        StringAssert.Contains(run.AnswerToStep(0), "62 6F 6F 74");
    });

    [TestMethod]
    [AgentCovers("tool:Serial/serial_disconnect")]
    public void SerialDisconnect_ClosesThePort() => OnUi(async (page, end, _) =>
    {
        await page.CalledAsync("serial_connect");

        var run = await page.CalledAsync("serial_disconnect");

        run.AssertCalledOnce("serial_disconnect");
        Assert.IsFalse(end.IsOpen);
        Assert.IsFalse(Model(page).IsConnected);
    });

    // ── The same things, from the page's buttons ──────────────────────────────

    [TestMethod]
    [AgentCovers("action:Serial/Serial_Connect")]
    [AgentCovers("action:Serial/Serial_Disconnect")]
    [CoversNode("serial-ui")]
    public void TheConnectAndDisconnectButtons_DoWhatTheirToolsDo() => OnUi(async (page, end, _) =>
    {
        page.Press("Serial_Connect");
        await page.SettleUntilAsync(() => Model(page).IsConnected, "the button never opened the port");
        page.Press("Serial_Disconnect");
        Assert.IsFalse(end.IsOpen);

        await page.CalledAsync("serial_connect");

        Assert.AreEqual(2, end.Openings.Count);
        Assert.AreEqual(end.Openings[0], end.Openings[1]);
    });

    [TestMethod]
    [AgentCovers("action:Serial/Serial_Send")]
    [AgentCovers("action:Serial/Serial_SendHex")]
    [CoversNode("serial-ui")]
    public void TheSendButton_WritesWhatTheSendToolWrites() => OnUi(async (page, end, shell) =>
    {
        await page.CalledAsync("serial_connect");

        Model(page).SendText = "AT";
        page.Settle();
        page.Press("Serial_Send");
        await page.SettleUntilAsync(() => end.Written.Count == 1, "the button never sent");
        page.Toggle("Serial_SendHex");
        Model(page).SendText = "02 10 FF";
        page.Settle();
        page.Press("Serial_Send");
        await page.SettleUntilAsync(() => end.Written.Count == 2, "the button never sent the bytes");

        await page.CalledAsync("serial_send", new JsonObject { ["text"] = "AT", ["wait_ms"] = 0 });
        await page.CalledAsync("serial_send", new JsonObject { ["text"] = "02 10 FF", ["hex"] = true, ["wait_ms"] = 0 });

        Assert.AreEqual(Hex(end, 0), Hex(end, 2));
        Assert.AreEqual(Hex(end, 1), Hex(end, 3));
        Assert.AreEqual(1, shell.Questions.Count, "the button asks before its first send, as the tool's approval does");
    });

    [TestMethod]
    [AgentCovers("action:Serial/Serial_RefreshPorts")]
    [CoversNode("serial-ui")]
    public void TheRefreshButton_ListsThePortsTheToolLists() => OnUi(async (page, _, _) =>
    {
        Model(page).Ports.RemoveAt(1);

        page.Press("Serial_RefreshPorts");

        CollectionAssert.AreEqual(new[] { "COM7", "COM9" }, Model(page).Ports.Select(p => p.Name).ToArray());
        var run = await page.CalledAsync("serial_ports");
        StringAssert.Contains(run.AnswerToStep(0), "COM9");
    });

    // ── The port's settings, the control lines, and the transcript ─────────────

    [TestMethod]
    [AgentCovers("action:Serial/Serial_Port")]
    [AgentCovers("action:Serial/Serial_Baud")]
    [AgentCovers("action:Serial/Serial_DataBits")]
    [AgentCovers("action:Serial/Serial_Parity")]
    [AgentCovers("action:Serial/Serial_StopBits")]
    [AgentCovers("action:Serial/Serial_Handshake")]
    [CoversNode("serial-ui")]
    public void TheSettingsChosenOnThePage_OpenWhatSerialConnectOpens() => OnUi(async (page, end, _) =>
    {
        var model = Model(page);
        page.Pick("Serial_Port", model.Ports.Single(p => p.Name == "COM9"));
        page.Pick("Serial_Baud", 9600);
        page.Pick("Serial_DataBits", 7);
        page.Pick("Serial_Parity", model.Parities.Single(c => c.Value.Equals(System.IO.Ports.Parity.Even)));
        page.Pick("Serial_StopBits", model.StopBitsChoices.Single(c => c.Value.Equals(System.IO.Ports.StopBits.Two)));
        page.Pick("Serial_Handshake", model.Handshakes.Single(c => c.Value.Equals(System.IO.Ports.Handshake.RequestToSend)));
        page.Press("Serial_Connect");
        await page.SettleUntilAsync(() => model.IsConnected, "the button never opened the port");
        page.Press("Serial_Disconnect");

        var unknown = await page.CalledAsync("serial_connect", new JsonObject { ["handshake"] = "sometimes" });
        StringAssert.Contains(unknown.AnswerToStep(0), "Unknown handshake 'sometimes'");
        Assert.AreEqual(1, end.Openings.Count);

        await page.CalledAsync("serial_connect", new JsonObject
        {
            ["port"] = "COM9", ["baud"] = 9600, ["data_bits"] = 7, ["parity"] = "even", ["stop_bits"] = "2", ["handshake"] = "RequestToSend",
        });

        Assert.AreEqual(2, end.Openings.Count);
        Assert.AreEqual(end.Openings[0], end.Openings[1], "the tool opens the port with what the page's lists chose");
        Assert.AreEqual("COM9", end.Openings[1].Port);
    });

    [TestMethod]
    [AgentCovers("tool:Serial/serial_send")]
    [AgentCovers("action:Serial/Serial_SendText")]
    [AgentCovers("action:Serial/Serial_LineEnding")]
    [CoversNode("serial-ui")]
    public void TheTextAndLineEndingChosenOnThePage_SendWhatSerialSendSends() => OnUi(async (page, end, shell) =>
    {
        await page.CalledAsync("serial_connect");
        page.TypeInto("Serial_SendText", "AT");
        page.Pick("Serial_LineEnding", Model(page).LineEndings.Single(c => c.Value.Equals(Nexaflow.Features.Serial.Models.SerialLineEnding.LF)));
        page.Press("Serial_Send");
        await page.SettleUntilAsync(() => end.Written.Count == 1, "the button never sent");

        await page.CalledAsync("serial_send", new JsonObject { ["text"] = "AT", ["line_ending"] = "lf", ["wait_ms"] = 0 });

        Assert.AreEqual("41540A", Hex(end, 0));
        Assert.AreEqual(Hex(end, 0), Hex(end, 1));
    });

    [TestMethod]
    [AgentCovers("tool:Serial/serial_set_lines")]
    [AgentCovers("action:Serial/Serial_Dtr")]
    [AgentCovers("action:Serial/Serial_Rts")]
    [CoversNode("serial-ai-act-serial-set-lines")]
    public void SerialSetLines_AsksFirst_AndRaisesTheLinesTheButtonsRaise() => OnUi(async (page, end, _) =>
    {
        await page.CalledAsync("serial_connect");
        page.Toggle("Serial_Dtr");
        page.Toggle("Serial_Rts");
        var byHand = (end.Dtr, end.Rts);
        page.Toggle("Serial_Dtr");
        page.Toggle("Serial_Rts");
        Assert.AreEqual((false, false), (end.Dtr, end.Rts));

        var declined = await page.CalledAsync("serial_set_lines", new JsonObject { ["dtr"] = true, ["rts"] = true }, approver: AgentTest.Declining());
        Assert.AreEqual(1, declined.Approver.BatchRequests);
        Assert.AreEqual((false, false), (end.Dtr, end.Rts), "a declined change leaves the lines as they were");

        var none = await page.CalledAsync("serial_set_lines");
        StringAssert.Contains(none.AnswerToStep(0), "Say which line");

        var run = await page.CalledAsync("serial_set_lines", new JsonObject { ["dtr"] = true, ["rts"] = true });

        run.AssertCalledOnce("serial_set_lines");
        Assert.AreEqual(byHand, (end.Dtr, end.Rts));
        Assert.AreEqual((true, true), byHand);
        await page.CalledAsync("serial_set_lines", new JsonObject { ["dtr"] = false });
        Assert.AreEqual((false, true), (end.Dtr, end.Rts), "a line left out stays as it is");
    });

    [TestMethod]
    [AgentCovers("tool:Serial/serial_set_view")]
    [AgentCovers("action:Serial/Serial_ShowHex")]
    [AgentCovers("action:Serial/Serial_Times")]
    [CoversNode("serial-ai-act-serial-set-view")]
    public void SerialSetView_ShowsTheTranscriptAsTheTogglesDo() => OnUi(async (page, _, _) =>
    {
        var model = Model(page);
        page.Toggle("Serial_ShowHex");
        page.Toggle("Serial_Times");
        var byHand = (model.ShowHex, model.ShowTimes);
        page.Toggle("Serial_ShowHex");
        page.Toggle("Serial_Times");
        Assert.AreEqual((false, true), (model.ShowHex, model.ShowTimes));

        var run = await page.CalledAsync("serial_set_view", new JsonObject { ["hex"] = true, ["times"] = false });

        run.AssertCalledOnce("serial_set_view");
        Assert.AreEqual(0, run.Approver.BatchRequests);
        Assert.AreEqual(byHand, (model.ShowHex, model.ShowTimes));
        Assert.AreEqual((true, false), byHand);
    });

    [TestMethod]
    [AgentCovers("tool:Serial/serial_clear")]
    [AgentCovers("action:Serial/Serial_Clear")]
    [CoversNode("serial-ai-act-serial-clear")]
    public void SerialClear_AsksFirst_AndEmptiesWhatTheClearButtonEmpties() => OnUi(async (page, end, _) =>
    {
        var model = Model(page);
        await page.CalledAsync("serial_connect");
        async Task Fill()
        {
            await page.CalledAsync("serial_send", new JsonObject { ["text"] = "AT", ["wait_ms"] = 0 });
            end.Arrive("OK\r\n");
            model.TakeIn();
        }

        await Fill();
        page.Press("Serial_Clear");
        var byHand = (model.Transcript.Count, model.BytesIn, model.BytesOut);

        await Fill();
        var filled = model.Transcript.Count;
        var declined = await page.CalledAsync("serial_clear", approver: AgentTest.Declining());
        Assert.AreEqual(1, declined.Approver.BatchRequests);
        Assert.AreEqual(filled, model.Transcript.Count, "a declined clear leaves the transcript");

        var run = await page.CalledAsync("serial_clear");

        run.AssertCalledOnce("serial_clear");
        Assert.AreEqual(byHand, (model.Transcript.Count, model.BytesIn, model.BytesOut));
        Assert.AreEqual(0, model.Transcript.Count);
    });

    [TestMethod]
    [AgentCovers("tool:Serial/serial_save_transcript")]
    [AgentCovers("action:Serial/Serial_Save")]
    [CoversNode("serial-ai-act-serial-save-transcript")]
    public void SerialSaveTranscript_AsksFirst_AndWritesWhatTheSaveButtonWrites() => UiTurns.OnUi(async () =>
    {
        var folder = TestTemp.CreateSubdirectory("agent-serial-").FullName;
        var byHand = Path.Combine(folder, "hand.txt");
        var byTool = Path.Combine(folder, "tool.txt");
        var end = new FakeSerialEnd();
        var shell = new DoubledShell { PicksSave = byHand };
        using var page = await OpenedPage.OpenAsync(PageSamples.SerialTerminal(end, shell));
        await page.CalledAsync("serial_connect");
        await page.CalledAsync("serial_send", new JsonObject { ["text"] = "AT", ["wait_ms"] = 0 });
        end.Arrive("OK\r\n");
        Model(page).TakeIn();

        page.Press("Serial_Save");
        await page.SettleUntilAsync(() => File.Exists(byHand), "the button never wrote the file");

        var relative = await page.CalledAsync("serial_save_transcript", new JsonObject { ["file"] = "tool.txt" });
        StringAssert.Contains(relative.AnswerToStep(0), "must be a full path");
        var declined = await page.CalledAsync("serial_save_transcript", new JsonObject { ["file"] = byTool }, approver: AgentTest.Declining());
        Assert.AreEqual(1, declined.Approver.BatchRequests);
        Assert.IsFalse(File.Exists(byTool), "a declined save writes nothing");

        var run = await page.CalledAsync("serial_save_transcript", new JsonObject { ["file"] = byTool });

        run.AssertCalledOnce("serial_save_transcript");
        Assert.AreEqual(File.ReadAllText(byHand), File.ReadAllText(byTool));
        StringAssert.Contains(File.ReadAllText(byTool), "OK");
    });
}
