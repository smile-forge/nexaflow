using System.Globalization;
using System.IO.Ports;
using System.Text;
using System.Text.Json.Nodes;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Serial.Models;
using Nexaflow.Features.Serial.ViewModels;

namespace Nexaflow.Features.Serial.ClientTools;

/// <summary>
/// The agent's hands on the terminal. Reading needs no approval; opening the port and sending both reach the device
/// and are approved by the user each time.
/// </summary>
public static class SerialTools
{
    public static IReadOnlyList<IClientTool> For(SerialViewModel page) =>
    [
        new DelegateClientTool("serial_ports",
            "Lists the machine's COM ports and the device behind each.",
            [],
            ToolSafety.SafeOperation,
            (_, _) =>
            {
                page.RefreshPortsCommand.Execute(null);
                var text = string.Join("\n", page.Ports.Select(p => $"- {p.DisplayName}{(p.InstanceId is { } id ? $" ({id})" : "")}"));
                return Task.FromResult(ToolResult.Ok($"{page.Ports.Count} port(s)", text.Length == 0 ? "No COM ports." : text));
            },
            parallelizable: true),

        new DelegateClientTool("serial_read",
            "The end of the transcript: what came in (←) and went out (→), with times. Can wait a moment for more to arrive first.",
            [new ClientToolParameter("lines", "How many lines, 1–500. Default 50.", Required: false, Type: "integer"),
             new ClientToolParameter("wait_ms", "Wait this long for new data first, 0–10000. Default 0.", Required: false, Type: "integer"),
             new ClientToolParameter("hex", "Include each line's bytes in hex.", Required: false, Type: "boolean")],
            ToolSafety.SafeOperation,
            async (args, ct) =>
            {
                int wait = Math.Clamp(ToolArgs.Int(args, "wait_ms", 0), 0, 10_000);
                if (wait > 0) { await Task.Delay(wait, ct); page.TakeIn(); }
                int lines = Math.Clamp(ToolArgs.Int(args, "lines", 50), 1, 500);
                return ToolResult.Ok($"{Math.Min(lines, page.Transcript.Count)} line(s) from {page.Port}", page.TranscriptText(lines, ToolArgs.Bool(args, "hex")));
            }),

        new DelegateClientTool("serial_connect",
            "Opens the port. Settings left out keep what the page shows. Opening can reset a microcontroller (DTR), so the user approves it.",
            [new ClientToolParameter("port", "e.g. 'COM5'. Defaults to the page's port.", Required: false),
             new ClientToolParameter("handshake", "None, XOnXOff, RequestToSend or RequestToSendXOnXOff.", Required: false),
             new ClientToolParameter("baud", "Baud rate, e.g. 115200.", Required: false, Type: "integer"),
             new ClientToolParameter("data_bits", "5–8.", Required: false, Type: "integer"),
             new ClientToolParameter("parity", "None, Odd, Even, Mark or Space.", Required: false),
             new ClientToolParameter("stop_bits", "1, 1.5 or 2.", Required: false)],
            ToolSafety.RequiresApproval,
            async (args, _) =>
            {
                var parity = page.Parity;
                if (ToolArgs.Str(args, "parity") is { } wantedParity
                    && (!Enum.TryParse(wantedParity, true, out parity) || !Enum.IsDefined(parity)))
                    return ToolResult.Error($"Unknown parity '{wantedParity}' — None, Odd, Even, Mark or Space.");

                StopBits? stopBits = ToolArgs.Str(args, "stop_bits") switch
                {
                    null  => page.StopBits,
                    "1"   => StopBits.One,
                    "1.5" => StopBits.OnePointFive,
                    "2"   => StopBits.Two,
                    _     => null,
                };
                if (stopBits is not { } stop)
                    return ToolResult.Error($"Unknown stop bits '{ToolArgs.Str(args, "stop_bits")}' — 1, 1.5 or 2.");

                var handshake = page.Handshake;
                if (ToolArgs.Str(args, "handshake") is { } wantedHandshake
                    && (!Enum.TryParse(wantedHandshake, true, out handshake) || !Enum.IsDefined(handshake)))
                    return ToolResult.Error($"Unknown handshake '{wantedHandshake}' — None, XOnXOff, RequestToSend or RequestToSendXOnXOff.");

                if (ToolArgs.Str(args, "port") is { } port) page.Retarget(port);
                var baud = ToolArgs.IntOrNull(args, "baud") ?? page.BaudRate;
                var dataBits = ToolArgs.IntOrNull(args, "data_bits") is { } bits ? Math.Clamp(bits, 5, 8) : page.DataBits;

                // As the page's own lists, which are greyed while the port is open: both ends must agree, so a change takes a new opening.
                  if (page.IsConnected && (baud, dataBits, parity, stop, handshake) != (page.BaudRate, page.DataBits, page.Parity, page.StopBits, page.Handshake))
                    return ToolResult.Error($"{page.Port} is already open at {page.Settings.Summary} and its settings are fixed while it is — "
                                          + "serial_disconnect first, then serial_connect.");

                  (page.BaudRate, page.DataBits, page.Parity, page.StopBits, page.Handshake) = (baud, dataBits, parity, stop, handshake);
                var said = await page.ConnectCoreAsync();
                page.Status = said;
                return page.IsConnected ? ToolResult.Ok($"Connected to {page.Port}", said) : ToolResult.Error(said);
            }),

        new DelegateClientTool("serial_send",
            "Sends to the device: text with a line ending, or bytes as hex. Can wait for the reply and return it.",
            [new ClientToolParameter("text", "What to send. With hex=true, bytes as hex such as '02 10 FF'."),
             new ClientToolParameter("hex", "Send 'text' as hex bytes rather than characters.", Required: false, Type: "boolean"),
             new ClientToolParameter("line_ending", "After text: none, cr, lf or crlf. Default: the page's choice.", Required: false),
             new ClientToolParameter("wait_ms", "Wait this long for a reply and return it, 0–10000. Default 500.", Required: false, Type: "integer")],
            ToolSafety.RequiresApproval,
            async (args, ct) =>
            {
                if (!page.IsConnected) return ToolResult.Error($"{page.Port} is not connected — serial_connect first.");
                SerialLineEnding? chosen = ToolArgs.Str(args, "line_ending")?.ToLowerInvariant() switch
                {
                    null => page.LineEnding,
                    "none" => SerialLineEnding.None, "cr" => SerialLineEnding.CR, "lf" => SerialLineEnding.LF, "crlf" => SerialLineEnding.CRLF,
                    _ => null,
                };
                if (chosen is not { } ending)
                    return ToolResult.Error($"Unknown line ending '{ToolArgs.Str(args, "line_ending")}' — none, cr, lf or crlf. Nothing was sent.");
                if (!SerialPayload.TryEncode(ToolArgs.Str(args, "text") ?? "", ToolArgs.Bool(args, "hex"), ending, out var bytes, out var error))
                    return ToolResult.Error(error!);
                int before = page.Transcript.Count;
                var (sent, message) = await page.SendCoreAsync(bytes, ct);
                page.Status = message;
                if (!sent) return ToolResult.Error(message);
                int wait = Math.Clamp(ToolArgs.Int(args, "wait_ms", 500), 0, 10_000);
                if (wait > 0) { await Task.Delay(wait, ct); page.TakeIn(); }
                var reply = string.Join("\n", page.Transcript.Skip(before).Where(l => l.Direction == SerialDirection.Received).Select(l => $"{l.Time} ← {l.Text}"));
                return ToolResult.Ok(message, reply.Length == 0 ? $"{message}. Nothing came back in {wait} ms." : $"{message}. Reply:\n{reply}");
            }),

        new DelegateClientTool("serial_set_lines",
            "Raises or drops the DTR and RTS control lines, as the page's DTR and RTS buttons do. Many boards reset on a change of DTR, so the user approves it. Lines left out stay as they are.",
            [new ClientToolParameter("dtr", "true to raise DTR, false to drop it.", Required: false, Type: "boolean"),
             new ClientToolParameter("rts", "true to raise RTS, false to drop it.", Required: false, Type: "boolean")],
            ToolSafety.RequiresApproval,
            (args, _) =>
            {
                if (args["dtr"] is null && args["rts"] is null) return Task.FromResult(ToolResult.Error("Say which line to set: dtr, rts or both."));
                if (args["dtr"] is not null) page.Dtr = ToolArgs.Bool(args, "dtr");
                if (args["rts"] is not null) page.Rts = ToolArgs.Bool(args, "rts");
                var said = $"DTR {(page.Dtr ? "on" : "off")}, RTS {(page.Rts ? "on" : "off")}{(page.IsConnected ? "" : " — kept for when the port is opened")}.";
                return Task.FromResult(ToolResult.Ok(said, said));
            }),

        new DelegateClientTool("serial_set_view",
            "Chooses how the transcript is shown: each line's bytes as hex, and each line's time. Changes only the page's view; serial_read still gives either on request.",
            [new ClientToolParameter("hex", "true to show bytes as hex.", Required: false, Type: "boolean"),
             new ClientToolParameter("times", "true to show each line's time.", Required: false, Type: "boolean")],
            ToolSafety.SafeOperation,
            (args, _) =>
            {
                if (args["hex"] is not null) page.ShowHex = ToolArgs.Bool(args, "hex");
                if (args["times"] is not null) page.ShowTimes = ToolArgs.Bool(args, "times");
                var said = $"Hex {(page.ShowHex ? "shown" : "hidden")}, times {(page.ShowTimes ? "shown" : "hidden")}.";
                return Task.FromResult(ToolResult.Ok(said, said));
            }),

        new DelegateClientTool("serial_clear",
            "Empties the transcript and the byte counts, as the page's Clear button does. What was in it cannot be got back, so the user approves it.",
            [],
            ToolSafety.RequiresApproval,
            (_, _) =>
            {
                var lines = page.Transcript.Count;
                page.ClearCommand.Execute(null);
                return Task.FromResult(ToolResult.Ok($"Cleared {lines} line(s)", $"Cleared {lines} line(s) from the transcript."));
            }),

        new DelegateClientTool("serial_save_transcript",
            "Writes the whole transcript, with each line's hex beneath, to a text file, as the page's Save button does. An existing file of that name is replaced.",
            [new ClientToolParameter("file", "The file to write, as a full path.")],
            ToolSafety.RequiresApproval,
            async (args, _) =>
            {
                var file = ToolArgs.Str(args, "file") ?? "";
                if (!Path.IsPathFullyQualified(file)) return ToolResult.Error("'file' must be a full path.");
                try { await page.SaveTranscriptToAsync(file); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    return ToolResult.Error($"Could not write {file}: {e.Message}");
                }
                return ToolResult.Ok(page.Status, $"Saved {page.Transcript.Count} line(s) to {file}.");
            }),

        new DelegateClientTool("serial_disconnect",
            "Closes the port.",
            [],
            ToolSafety.SafeOperation,
            (_, _) =>
            {
                page.DisconnectCommand.Execute(null);
                return Task.FromResult(ToolResult.Ok($"Closed {page.Port}", page.Status));
            }),
    ];
}
