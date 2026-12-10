using System.IO;
using System.Text;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Providers.Common;

namespace Nexaflow.Assistant.Agent;

/// <summary>
/// One agent run as the model saw it — every message it was sent and everything it wrote back, whole — written to a
/// file of its own in the folder <see cref="Variable"/> names. For reading what the model was actually given when a
/// run goes wrong; nothing is written unless the variable is set.
/// </summary>
internal sealed class RunTranscript
{
    public const string Variable = "NEXAFLOW_AI_TRANSCRIPTS";

    private readonly string _path;
    private int _written;
    private string? _offered;
    private string? _instructions;

    private RunTranscript(string path) => _path = path;

    /// <summary>A run's transcript, written into the folder <see cref="Variable"/> names — none where it names none.</summary>
    public static RunTranscript? Begin(string input)
        => Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } folder ? Begin(input, folder) : null;

    /// <summary>A run's transcript, written into <paramref name="folder"/> and named for when it began and what was asked.</summary>
    public static RunTranscript Begin(string input, string folder)
    {
        Directory.CreateDirectory(folder);
        var name = string.Concat(input.Where(char.IsLetterOrDigit).Take(40));
        return new RunTranscript(Path.Combine(folder, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}-{name}.txt"));
    }

    /// <summary>A step of the run: the messages sent that were not in an earlier step — the calls a reply made, and the call
    /// a tool message answers — the tools offered and the instructions when they were chosen again, and what the model
    /// wrote.</summary>
    public void Step(IReadOnlyList<LlmMessage> sent, IReadOnlyList<IClientTool> offered, string written)
    {
        var text = new StringBuilder();
        var names = string.Join(", ", offered.Select(t => t.Name));
        if (names != _offered)
        {
            text.Append(">>> tools offered\n").Append(names).Append("\n\n");
            _offered = names;
        }
        if (_written > 0 && sent.Count > 0 && sent[0].Text != _instructions)
            text.Append(">>> ").Append(sent[0].Role).Append(", written again\n").Append(sent[0].Text).Append("\n\n");
        if (sent.Count > 0) _instructions = sent[0].Text;

        for (; _written < sent.Count; _written++)
        {
            var message = sent[_written];
            text.Append(">>> ").Append(message.Role);
            if (message.Answers is { } answered) text.Append(", answering ").Append(answered.Name).Append(' ').Append(answered.Id);
            text.Append('\n').Append(message.Text);
            foreach (var call in message.ToolCalls ?? [])
                text.Append("\n[call ").Append(call.Name).Append(' ').Append(call.Id).Append(' ').Append(call.Arguments.ToJsonString(ToolCatalog.Readable)).Append(']');
            text.Append("\n\n");
        }
        text.Append("<<< written\n").Append(written).Append("\n\n");
        Append(text.ToString());
    }

    /// <summary>A step's misread calls, written again in a context of their own: what took the step's place.</summary>
    public void Repaired(string written) => Append($"<<< written again, in place of the above\n{written}\n\n");

    private void Append(string text)
    {
        try { File.AppendAllText(_path, text); }
        catch (IOException) { /* a transcript is a diagnostic: the run goes on without it */ }
    }
}
