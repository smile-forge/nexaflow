using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// The bar over a console: a line that is plainly a command shows whose it is and runs, no model asked; one that could be either is put
/// to a model, and runs only if that says it is a command, else the assistant answers it; and Up in the bar brings back what was run.
/// </summary>
public partial class AiBarJourneyTests
{
    /// <summary>Commands however read: they print their words and nothing else.</summary>
    private const string Plain = "echo harbour", RunByModel = "echo ferry leaves at nine", LeftToAssistant = "echo market opens at ten";

    private void OverAConsole()
    {
        CheckDoes("Cmd Here opens a console", "CmdHereAction", () => WaitForId("ConsoleView", 15) is not null);
        Check("on its prompt", () => WaitForFs(() => Terminal().Contains('>'), 20));
        int asked = Model.Asked.Count, answered = ChatAsked.Count;

        Check("A command typed in the bar shows the console's sign", () => TypeInTheBox(Plain) && WaitForFs(() => Status() == "Handler: >", 5));
        Check("Enter runs it in the console", () => Send() && WaitForFs(() => Printed("harbour"), 15));
        Check("and no model was asked", () => Model.Asked.Count == asked);

        Model.Answer(request => Routes(request, RunByModel), _ => ScriptedReply.Says("1"));
        Check("A line that could be either shows no sign", () => TypeInTheBox(RunByModel) && WaitForFs(() => Status() is not "Handler: >", 5));
        Check("Called a command by the model, it runs", () => Send() && WaitForFs(() => Printed("ferry leaves at nine"), 15));
        Check("and the assistant did not answer it", () => ChatAsked.Count == answered);

        ChatSays(LeftToAssistant, ScriptedReply.Says("It opens at ten."));
        Check("Not called one, the assistant answers it", () => TypeInTheBox(LeftToAssistant) && Send() && BarComesToSay("It opens at ten."));
        Check("the model having been asked which", () => Model.Asked.Any(request => Routes(request, LeftToAssistant)));
        Check("and it did not run", () => !Terminal().Contains("market opens", StringComparison.Ordinal));
        PutAnswerAway();

        // Brought back behind the console's sign, so sent as it stands it runs again.
        Check("Up in the empty bar brings back the last command run", () =>
        {
            WaitForId("AiInputBox", 5)?.Click();
            if (!InFront()) return false;
            Keyboard.Type(VirtualKeyShort.UP);
            return WaitForFs(() => Box() == ">" + RunByModel, 3);
        });
        Check("and again, the one before it", () =>
        {
            Keyboard.Type(VirtualKeyShort.UP);
            return WaitForFs(() => Box() == ">" + Plain, 3);
        });
        Check("The box clears", ClearBox);
    }

    /// <summary>The router asking which handler <paramref name="line"/> is for.</summary>
    private static bool Routes(ModelRequest request, string line)
        => request.Model == Weigh && request.System.Contains("routing assistant", StringComparison.Ordinal) && request.LastSaid.Contains(line, StringComparison.Ordinal);

    private bool Send()
    {
        if (!InFront()) return false;
        Keyboard.Type(VirtualKeyShort.RETURN);
        return WaitForFs(() => Box().Length == 0, 5);
    }

    private string Terminal() => WaitForId("Console_Terminal", 1)?.Patterns.Value.PatternOrDefault?.Value.ValueOrDefault ?? "";

    /// <summary>
    /// Whether a command printed <paramref name="words"/>: a row of nothing else, and the blank row cmd leaves under what a command printed.
    /// Not looked for in the line it was typed on, which Windows' console rubs the last letter out of where the prompt is just as wide as it is.
    /// </summary>
    private bool Printed(string words)
    {
        var rows = Terminal().Split('\n').Select(row => row.TrimEnd()).ToList();
        return Enumerable.Range(0, rows.Count - 1).Any(at => rows[at] == words && rows[at + 1].Length == 0);
    }
}
