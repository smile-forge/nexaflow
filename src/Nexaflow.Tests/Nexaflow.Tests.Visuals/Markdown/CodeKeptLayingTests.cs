using System.Collections.Generic;
using System.Linq;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Markdown.Editing;
using Nexaflow.Tests.Visuals.Markdown.Docx;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Markdown.Lines;

namespace Nexaflow.Tests.Visuals.Markdown;

/// <summary>
/// Code typed in is laid as it would be laid from nothing: its lines are laid a run at a time, and a run nothing was written in is the run laid
/// before, put down again where it now stands — after a letter typed in a line, a line put in above it or taken out, every piece is where it
/// would be and stands for what it would.
/// </summary>
[TestClass]
[CoversNode("markdown-long-reading")]
public class CodeKeptLayingTests
{
    private static readonly string Sample = string.Concat(Enumerable.Range(0, 200).Select(line => $"const value{line} = compute({line}, \"text {line}\");\n"));

    [TestMethod]
    public void LettersTyped_LinesPutIn_AndLinesTakenOut_AreLaidAsTheCodeLaidFromNothing() => UiThread.Run(() =>
    {
        var engine = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light);
        var state = WrittenState.AtEnd(Sample);
        engine.Lay("plaintext", state.Document, AvaloniaStyles.Light, 1000, false, state.State);

        // Plain text, which a highlighter colours later in neither laying, so the two are laid from the same runs.
        void Laid(string what) =>
            DocxKeptLayingTests.Same(new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light).Lay("plaintext", state.Document, AvaloniaStyles.Light, 1000, false),
                                     engine.Lay("plaintext", state.Document, AvaloniaStyles.Light, 1000, false, state.State), what);

        for (var letter = 0; letter < 3; letter++)
        {
            state = state.MoveCaretTo(state.Document.ToString().IndexOf("value100") + "value100".Length).OnceWritten(w => w.Writing("x"));
            Laid($"letter {letter + 1} typed in line 100");
        }

        state = state.MoveCaretTo(state.Document.ToString().IndexOf("const value5 ")).OnceWritten(w => w.Writing("let put = 1;\n"));
        Laid("a line put in above");

        state = state.MoveCaretTo(state.Document.ToString().IndexOf("value150") + "value150".Length).OnceWritten(w => w.Writing("y"));
        Laid("a letter typed further down, after the line put in");

        var taken = state.Document.ToString().IndexOf("let put = 1;\n");
        state = state.Select(taken, "let put = 1;\n".Length).OnceWritten(w => w.Writing(string.Empty));
        Laid("the line taken out again");

        state = state.MoveCaretTo(state.Document.Length).OnceWritten(w => w.Writing("// the end"));
        Laid("a line typed at the very end");
    });

    [TestMethod]
    public void ALetterTypedInOneLine_LaysTheGroupOfLinesItIsIn_AndEveryOtherGroupIsTheGroupItWasLaidAs() => UiThread.Run(() =>
    {
        var engine = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light);
        var state = WrittenState.AtEnd(Sample);
        engine.Lay("javascript", state.Document, AvaloniaStyles.Light, 1000, false, state.State);

        // The first laying after one from nothing keeps each line as it was laid; from the next, the groups are kept whole.
        state = state.MoveCaretTo(state.Document.ToString().IndexOf("value100") + "value100".Length).OnceWritten(w => w.Writing("x"));
        var before = Groups(engine.Lay("javascript", state.Document, AvaloniaStyles.Light, 1000, false, state.State));

        for (var letter = 0; letter < 3; letter++)
        {
            state = state.MoveCaretTo(state.Document.ToString().IndexOf("value100") + "value100".Length).OnceWritten(w => w.Writing("x"));
            var after = Groups(engine.Lay("javascript", state.Document, AvaloniaStyles.Light, 1000, false, state.State));

            Assert.AreEqual(before.Count, after.Count, "as many groups as before");
            Assert.AreEqual(1, Enumerable.Range(0, after.Count).Count(group => !ReferenceEquals(before[group], after[group])), "only the group written in is laid again");

            before = after;
        }

        // The trees of the outermost groups of lines, in order.
        static List<LayoutTree> Groups(Laid laid)
        {
            var groups = new List<LayoutTree>();
            Gathered(laid.Tree);

            return groups;

            void Gathered(LayoutTree tree)
            {
                foreach (var (_, mount) in tree.Mounts)
                {
                    if (mount.Tree.Root.Kind is LineKinds.Run or LineKinds.Block) groups.Add(mount.Tree);
                    else Gathered(mount.Tree);
                }
            }
        }
    });
}
