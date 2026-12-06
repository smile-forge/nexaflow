using System.Linq;
using Nexaflow.Services.Initiatives.Cli;
using Nexaflow.Services.Initiatives.Product.Model;

using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Initiatives.Cli;

/// <summary>
/// One batch instruction, dispatched the way a script line is. Batch is the only transactional way to edit
/// the tree — every line parses and applies in memory, and a single bad line means nothing is written — so
/// what it does and does not accept is the contract, not an implementation detail.
/// </summary>
[TestClass]
[CoversNode("nfi-batch")]
public class BatchInstructionTests
{
    private static ProductState WithLinks(params Snaplink[] links) => new()
    {
        Product = new ProductDocument { Product = "P" },
        Nodes = new()
        {
            ["n"] = new ProductNode
            {
                Title = "n",
                Concerns = [new ConcernLink { Tag = "tests", Snaplinks = [.. links] }]
            }
        }
    };

    private static (bool Ok, string Message) Run(ProductState s, string line) =>
        Program.ApplyOne(s, [.. Program.Tokenize(line, out _)]);

    /// <summary>A move breaks several snaplinks at once; running them as separate remap calls means a
    /// half-applied tree if the third path is wrong. As a batch instruction they land together or not at all.</summary>
    [TestMethod]
    public void Remap_IsABatchInstruction()
    {
        var s = WithLinks(new Snaplink { Type = "code", Doc = "old/A.cs", Class = "A" });

        var (ok, msg) = Run(s, "remap old/A.cs new/A.cs");

        Assert.IsTrue(ok, msg);
        Assert.AreEqual("new/A.cs", s.Nodes["n"].Concerns!.Single().Snaplinks!.Single().Doc);
    }

    /// <summary>Standalone, "nothing referenced that path" is a fair answer. In a script the path came from
    /// a move the author already made, so a miss means the script is wrong — and batch must abort, not
    /// silently apply the other nine lines.</summary>
    [TestMethod]
    public void Remap_InABatch_FailsWhenNothingMatched()
    {
        var s = WithLinks(new Snaplink { Type = "code", Doc = "old/A.cs", Class = "A" });

        var (ok, msg) = Run(s, "remap does/not/exist.cs new/A.cs");

        Assert.IsFalse(ok);
        StringAssert.Contains(msg, "nothing to remap");
    }

    [TestMethod]
    public void RemoveSnaplink_AddressesOneLinkByItsFields()
    {
        var s = WithLinks(
            new Snaplink { Type = "code", Doc = "tests/A.cs", Class = "A", Method = "One" },
            new Snaplink { Type = "code", Doc = "tests/A.cs", Class = "A", Method = "Two" });

        var (ok, msg) = Run(s, "remove-snaplink n --concern tests --doc tests/A.cs --method Two");

        Assert.IsTrue(ok, msg);
        Assert.AreEqual("One", s.Nodes["n"].Concerns!.Single().Snaplinks!.Single().Method);
    }

    /// <summary>Two ways to name the same link that disagree the moment anything reorders the list. Picking
    /// one silently would delete the entry next to the one the script meant.</summary>
    [TestMethod]
    public void RemoveSnaplink_RefusesAnIndexAndAMatcherTogether()
    {
        var s = WithLinks(new Snaplink { Type = "code", Doc = "tests/A.cs", Class = "A" });

        var (ok, msg) = Run(s, "remove-snaplink n --concern tests --index 0 --class A");

        Assert.IsFalse(ok);
        StringAssert.Contains(msg, "alternatives");
        Assert.AreEqual(1, s.Nodes["n"].Concerns!.Single().Snaplinks!.Count, "nothing was removed");
    }

    /// <summary>The whole reason set-snaplink can be batched: a listing of broken ast targets is a set of
    /// index-addressed edits, and running them one at a time re-validates the tree once per link.</summary>
    [TestMethod]
    public void SetSnaplink_IsABatchInstruction()
    {
        var s = WithLinks(new Snaplink { Type = "code", Doc = "src/A.cs", Class = "A", Ast = "Wrong" });

        var (ok, msg) = Run(s, "set-snaplink n --concern tests --index 0 --ast T:A/P:Right --expect Wrong");

        Assert.IsTrue(ok, msg);
        Assert.AreEqual("T:A/P:Right", s.Nodes["n"].Concerns!.Single().Snaplinks!.Single().Ast);
    }

    /// <summary>--index is a position, not an identity. Standalone that is fine — the listing was a moment ago —
    /// but a script carries a whole listing's worth of indices, and one add/remove line renumbers the rest.</summary>
    [TestMethod]
    public void SetSnaplink_InABatch_RequiresExpect()
    {
        var s = WithLinks(new Snaplink { Type = "code", Doc = "src/A.cs", Class = "A", Ast = "Wrong" });

        var (ok, msg) = Run(s, "set-snaplink n --concern tests --index 0 --ast T:A/P:Right");

        Assert.IsFalse(ok);
        StringAssert.Contains(msg, "--expect");
        Assert.AreEqual("Wrong", s.Nodes["n"].Concerns!.Single().Snaplinks!.Single().Ast, "nothing was written");
    }

    /// <summary>The renumbering this guards against, played out: the removal shifts link #1 into slot #0, so the
    /// index the author read now names a different link. --expect catches it instead of rewriting that one.</summary>
    [TestMethod]
    public void SetSnaplink_RefusesWhenTheIndexHasComeToMeanAnotherLink()
    {
        var s = WithLinks(
            new Snaplink { Type = "code", Doc = "src/A.cs", Class = "A", Ast = "First" },
            new Snaplink { Type = "code", Doc = "src/B.cs", Class = "B", Ast = "Second" });

        Assert.IsTrue(Run(s, "remove-snaplink n --concern tests --index 0").Ok);
        var (ok, msg) = Run(s, "set-snaplink n --concern tests --index 0 --ast T:A/P:Fixed --expect First");

        Assert.IsFalse(ok);
        StringAssert.Contains(msg, "no longer contains");
        Assert.AreEqual("Second", s.Nodes["n"].Concerns!.Single().Snaplinks!.Single().Ast, "the surviving link is untouched");
    }

    /// <summary>The gap this closes: nfi wrote first and validated afterwards, so a snaplink naming a file that
    /// was never there was accepted, saved, and only reported on. Given the root to resolve against, the line
    /// that named the target is the line that is refused.</summary>
    [TestMethod]
    public void AddSnaplink_RefusesATargetThatIsNotThere()
    {
        var root = NewRoot();
        try
        {
            var s = WithLinks();

            var (ok, msg) = Program.ApplyOne(s, [.. Program.Tokenize(
                "add-snaplink n --concern tests --type code --doc src/Ghost.cs --class Ghost", out _)], root);

            Assert.IsFalse(ok);
            StringAssert.Contains(msg, "file not found");
            Assert.AreEqual(0, s.Nodes["n"].Concerns!.Single().Snaplinks!.Count, "nothing was added");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    /// <summary>A node link names another node, so nothing on disk decides it — the tree does.</summary>
    [TestMethod]
    public void AddSnaplink_RefusesANodeTargetThatIsNotInTheTree()
    {
        var root = NewRoot();
        try
        {
            var (ok, msg) = Program.ApplyOne(WithLinks(),
                [.. Program.Tokenize("add-snaplink n --concern tests --type node --target nowhere", out _)], root);

            Assert.IsFalse(ok);
            StringAssert.Contains(msg, "not in the tree");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    /// <summary>The gate must not stand in the way of a link that does resolve.</summary>
    [TestMethod]
    public void AddSnaplink_AcceptsATargetThatIsThere()
    {
        var root = NewRoot();
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "src"));
            File.WriteAllText(Path.Combine(root, "src", "Real.cs"), "public class Real { public void Go() { } }");
            var s = WithLinks();

            var (ok, msg) = Program.ApplyOne(s, [.. Program.Tokenize(
                "add-snaplink n --concern tests --type code --doc src/Real.cs --class Real --method Go", out _)], root);

            Assert.IsTrue(ok, msg);
            Assert.AreEqual(1, s.Nodes["n"].Concerns!.Single().Snaplinks!.Count);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    /// <summary>remap rewrites every link matching a path, so no argument names one link and the check belongs
    /// to the write rather than the line — which is why the instruction itself still succeeds here.</summary>
    [TestMethod]
    public void Remap_IsNotArgumentChecked_BecauseItRewritesEnMasse()
    {
        var root = NewRoot();
        try
        {
            var s = WithLinks(new Snaplink { Type = "code", Doc = "old/A.cs", Class = "A" });

            var (ok, msg) = Program.ApplyOne(s, [.. Program.Tokenize("remap old/A.cs also/not/there/A.cs", out _)], root);

            Assert.IsTrue(ok, msg);
            Assert.AreEqual("also/not/there/A.cs", s.Nodes["n"].Concerns!.Single().Snaplinks!.Single().Doc);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static string NewRoot()
    {
        var root = Path.Combine(TestTemp.Root, $"batchgate_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }

    [TestMethod]
    public void AnUnknownInstruction_NamesWhatBatchAccepts()
    {
        var (ok, msg) = Run(WithLinks(), "validate .");

        Assert.IsFalse(ok);
        StringAssert.Contains(msg, "remap", "the supported-instruction list must stay in step with the dispatch");
    }

    /// <summary>A code link is listed — by describe, and by the refusal — as <c>Class.Method</c>, which no single field
    /// holds. An expectation copied from that listing is the link the author read, and must be accepted as it.</summary>
    [TestMethod]
    public void SetSnaplink_ExpectMatchesTheLinkAsItIsListed()
    {
        var s = WithLinks(new Snaplink { Type = "code", Doc = "src/A.cs", Class = "StatusToBrushConverter", Method = "Convert" });

        var (ok, msg) = Run(s, "set-snaplink n --concern tests --index 0 --doc src/B.cs --class StatusColours --expect StatusToBrushConverter.Convert");

        Assert.IsTrue(ok, msg);
        var link = s.Nodes["n"].Concerns!.Single().Snaplinks!.Single();
        Assert.AreEqual("src/B.cs", link.Doc);
        Assert.AreEqual("StatusColours", link.Class);
    }

    /// <summary>A batch file saved with CRLF endings: the line break is not part of the last argument, or an
    /// --expect at the end of a line could never match.</summary>
    [TestMethod]
    public void ACrlfLine_LeavesNoCarriageReturnOnItsLastArgument()
    {
        var tokens = Program.Tokenize("set-snaplink n --index 0 --expect \"Class.Method\"\r", out _);

        Assert.AreEqual("Class.Method", tokens[^1]);
        Assert.IsFalse(tokens.Any(t => t.Contains('\r')));
    }
}
