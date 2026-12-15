using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Lines;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Tests.Visuals.Markdown.Code;

/// <summary>
/// Code's lines grouped as its grammar nests them once what the grammar finds lands: the class a block, each method a block inside it — and a
/// letter typed in one method lays that method and the class holding it again, every other method put down as it was laid.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("code-folding")]
public class CodeLineGroupsTests
{
    private static readonly string Source = "public class Thing\n{\n"
        + string.Concat(Enumerable.Range(0, 20).Select(method => $"    void Run{method}()\n    {{\n        Go({method});\n        Go({method});\n    }}\n\n"))
        + "}\n";

    [TestMethod]
    public void OnceTheGrammarLands_TheLinesAreItsBlocks_AndALetterTypedInOneLaysOnlyTheBlocksHoldingIt() => UiThread.Run(() =>
    {
        var engine = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Dark);
        engine.EditedDocument = new EditedDocument(Source);
        engine.Show(new ShownAs(AvaloniaStyles.Dark) { Language = "csharp" });
        engine.Fit(480);

        for (var tries = 0; tries < 50 && engine.Foldable().Count == 0; tries++) Landed(engine);
        Landed(engine);

        var before = Groups(engine.Laid.Tree);
        Assert.IsTrue(before.Count(group => group.Root.Kind == LineKinds.Block) >= 3,
                      $"the class and the methods laid are blocks of their own: laid {string.Join(", ", Kinds(engine.Laid.Tree))}; folds {engine.Foldable().Count}");

        var at = Source.IndexOf("Go(1)", StringComparison.Ordinal);
        engine.Rewrite(ContentChange.Write(at, 0, "x", caret: at + 1), notify: false);
        Landed(engine);

        var after = Groups(engine.Laid.Tree);
        var made = after.Count(group => !before.Any(was => ReferenceEquals(was, group)));

        Assert.AreEqual(before.Count, after.Count, "as many groups laid as before");
        Assert.IsTrue(made is > 0 and <= 2, $"only the method typed in and the class holding it are laid again, not {made}");
    });

    /// <summary>
    /// Lays <paramref name="engine"/> again until nothing it was finding is still being found, taking in what landed each time: nothing shows this
    /// engine, so nothing takes in what landed for it on its own thread — taken in here, as whatever shows it would.
    /// </summary>
    private static void Landed(ContentEngine engine)
    {
        for (var tries = 0; tries < 50; tries++)
        {
            SpinWait.SpinUntil(() => !engine.Rereading, TimeSpan.FromMilliseconds(200));
            engine.MarkLanded();
            engine.Relay();
            if (!engine.Rereading) return;
        }
    }

    /// <summary>The trees every group of lines laid in <paramref name="tree"/> was laid as, at every depth, in order.</summary>
    private static List<LayoutTree> Groups(LayoutTree tree)
    {
        var groups = new List<LayoutTree>();
        Gathered(tree);

        return groups;

        void Gathered(LayoutTree at)
        {
            foreach (var (_, mount) in at.Mounts)
            {
                if (mount.Tree.Root.Kind is LineKinds.Run or LineKinds.Block) groups.Add(mount.Tree);
                Gathered(mount.Tree);
            }
        }
    }

    /// <summary>What each tree mounted in <paramref name="tree"/> was laid as, at every depth, with how deep.</summary>
    private static IEnumerable<string> Kinds(LayoutTree tree, int depth = 0)
    {
        foreach (var (_, mount) in tree.Mounts)
        {
            yield return $"{depth}:{mount.Tree.Root.Kind}";
            foreach (var inner in Kinds(mount.Tree, depth + 1)) yield return inner;
        }
    }
}
