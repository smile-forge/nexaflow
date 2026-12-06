using Nexaflow.Syntax;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Components.Syntax;

/// <summary>
/// A git conflict resolved by naming the side to keep. What is on trial is that the lines kept are the file's own, exactly
/// as they stand — endings and indentation included — and that anything short of one clear conflict is refused.
/// </summary>
[TestClass]
[CoversNode("syntax-structural-edit")]
public class ConflictResolutionTests
{
    private const string One =
        "<Project>\r\n" +
        "  <ItemGroup>\r\n" +
        "<<<<<<< HEAD\r\n" +
        "    <ProjectReference Include=\"A.csproj\" />\r\n" +
        "=======\r\n" +
        "    <ProjectReference Include=\"B.csproj\" />\r\n" +
        ">>>>>>> feature\r\n" +
        "  </ItemGroup>\r\n" +
        "</Project>\r\n";

    private static string Resolved(string source, StructuralEdit.ConflictSide take, int? number = null, bool all = false)
    {
        var result = StructuralEdit.ResolveConflict(source, take, number, all);
        Assert.IsTrue(result.Ok, result.Message);
        return result.NewText!;
    }

    private static string Refusal(string source, int? number = null, bool all = false)
    {
        var result = StructuralEdit.ResolveConflict(source, StructuralEdit.ConflictSide.Ours, number, all);
        Assert.IsFalse(result.Ok);
        return result.Message;
    }

    [TestMethod]
    public void Ours_KeepsTheLinesAboveTheDivider_AsTheyStand()
    {
        Assert.AreEqual(
            "<Project>\r\n  <ItemGroup>\r\n    <ProjectReference Include=\"A.csproj\" />\r\n  </ItemGroup>\r\n</Project>\r\n",
            Resolved(One, StructuralEdit.ConflictSide.Ours));
    }

    [TestMethod]
    public void Theirs_KeepsTheLinesBelowIt()
    {
        StringAssert.Contains(Resolved(One, StructuralEdit.ConflictSide.Theirs),
                              "  <ItemGroup>\r\n    <ProjectReference Include=\"B.csproj\" />\r\n  </ItemGroup>");
    }

    [TestMethod]
    public void Both_KeepsOursThenTheirs()
    {
        StringAssert.Contains(Resolved(One, StructuralEdit.ConflictSide.Both),
                              "    <ProjectReference Include=\"A.csproj\" />\r\n    <ProjectReference Include=\"B.csproj\" />\r\n");
    }

    [TestMethod]
    public void TheCommonAncestorOfADiff3Conflict_IsNeitherSide()
    {
        const string diff3 = "a\n<<<<<<< ours\nmine\n||||||| base\nold\n=======\nyours\n>>>>>>> theirs\nz\n";

        Assert.AreEqual("a\nmine\nyours\nz\n", Resolved(diff3, StructuralEdit.ConflictSide.Both));
    }

    [TestMethod]
    public void ACloserOnTheLastLine_LeavesNoLineBreakItDidNotHave()
    {
        Assert.AreEqual("a\r\nmine", Resolved("a\r\n<<<<<<< ours\r\nmine\r\n=======\r\nyours\r\n>>>>>>> theirs", StructuralEdit.ConflictSide.Ours));
    }

    [TestMethod]
    public void SeveralConflicts_AreRefused_NamingEach_UntilOneIsNamedOrAllTaken()
    {
        var two = One + "<<<<<<< HEAD\r\nx\r\n=======\r\ny\r\n>>>>>>> feature\r\n";

        var refusal = Refusal(two);
        StringAssert.Contains(refusal, "2 conflicts");
        StringAssert.Contains(refusal, "1 at line 3 (HEAD / feature)");
        StringAssert.Contains(refusal, "2 at line 10");

        var second = StructuralEdit.ResolveConflict(two, StructuralEdit.ConflictSide.Theirs, 2, all: false);
        Assert.IsTrue(second.Ok, second.Message);
        StringAssert.EndsWith(second.NewText!, "</Project>\r\ny\r\n");
        Assert.IsTrue(second.Notes.Any(n => n.Contains("1 conflict(s) left")), string.Join(" | ", second.Notes));

        StringAssert.EndsWith(Resolved(two, StructuralEdit.ConflictSide.Ours, all: true), "</Project>\r\nx\r\n");
    }

    [TestMethod]
    public void ANumberPastTheLast_IsRefused() => StringAssert.Contains(Refusal(One, number: 2), "no conflict 2");

    [TestMethod]
    public void AConflictNeverClosed_IsRefused_SayingWhere() =>
        StringAssert.Contains(Refusal("a\n<<<<<<< ours\nmine\n=======\nyours\n"), "opened at line 2 is never closed");

    [TestMethod]
    public void AMarkerOutOfPlace_IsRefused() =>
        StringAssert.Contains(Refusal("<<<<<<< ours\nmine\n>>>>>>> theirs\n"), "out of place");

    [TestMethod]
    public void AHeadingUnderline_IsTextNotAConflict() =>
        StringAssert.Contains(Refusal("Title\n=======\n\ntext\n"), "no conflict in this file");

    [TestMethod]
    public void AMarker_IsSevenOfOneCharacter_ThenALabelOrNothing()
    {
        Assert.IsTrue(StructuralEdit.IsConflictMarker("<<<<<<< HEAD"));
        Assert.IsTrue(StructuralEdit.IsConflictMarker("=======\r"));
        Assert.IsTrue(StructuralEdit.IsConflictMarker(">>>>>>>"));
        Assert.IsFalse(StructuralEdit.IsConflictMarker("======= x"), "the divider carries no label");
        Assert.IsFalse(StructuralEdit.IsConflictMarker("<<<<<<<< eight"));
        Assert.IsFalse(StructuralEdit.IsConflictMarker("    <<<<<<< indented"));
    }
}
