using Nexaflow.Syntax;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Components.Syntax;

/// <summary>
/// The indentation rule of a substitution, case by case, each asserted against the whole text the edit leaves. These tests
/// are its specification: the rule has been worked out again more than once, a different way each time, because what it
/// was lived only in the code. A change to how a substitution places whitespace changes a case here, by name.
/// <list type="bullet">
/// <item>In code, the tool handles whitespace: a find matches ignoring indentation, and text written flush-left lands
/// indented for where it goes.</item>
/// <item>A find that touches a string literal spanning lines is matched and written character for character. Whitespace
/// there is the string's value, so there is no right indentation to infer: the find must match it exactly, and the text
/// lands exactly as written. A find that matches only when indentation is ignored is refused, showing the lines with
/// their whitespace made visible.</item>
/// <item>A literal on one line is code: no line can start inside it, so placing lines never touches its value.</item>
/// <item>A file no grammar covers keeps the code rule: text lands at the margin of the line it is found on.</item>
/// <item>The margin is read off the find's first line with content, unless that line begins part-way along its line; a git
/// conflict marker sits at column 0 whatever the code around it, so it is passed over.</item>
/// <item>A line of the text at the text's own margin that is a line of the find, apart from whitespace, is that line kept: it
/// keeps the indentation the file gives it, and the lines after it are placed from its depth.</item>
/// <item>A find that empties its line — it runs to the line's end, only whitespace stands before it, and nothing replaces it
/// there — takes the line whole, so no indentation is left behind in front of the next line.</item>
/// <item>A line an edit leaves with its text and not its indentation is named in a note, since a re-indent can be meant.</item>
/// <item>An edit of a whole declaration moves every line of it alike, a literal's lines included, so what is inside keeps
/// its shape.</item>
/// </list>
/// </summary>
[TestClass]
[CoversNode("syntax-structural-edit")]
public class EditIndentationRuleTests
{
    private const string Holder = """"
        public class Holder
        {
            public string Text = """
                first
                    second
                third
                """;
        }
        """";

    private static string Substituted(string source, string target, string find, string text, bool regex = false)
    {
        var result = StructuralEdit.Apply("c-sharp", source, target, StructuralEdit.Op.Substitute, text,
                                          new StructuralEdit.Options(Find: find, FindIsRegex: regex));
        Assert.IsTrue(result.Ok, result.Message);
        return Lf(result.NewText!);
    }

    private static string Lf(string text) => text.Replace("\r\n", "\n");

    [TestMethod]
    public void InALiteral_AFindWithItsIndentation_IsReplacedCharacterForCharacter()
    {
        var edited = Substituted(Holder, "T:Holder", "            second", "        second");

        Assert.AreEqual(Lf(""""
            public class Holder
            {
                public string Text = """
                    first
                    second
                    third
                    """;
            }
            """"), edited);
    }

    [TestMethod]
    public void InALiteral_AFindPartWayAlongALine_KeepsWhatIsBeforeIt_AndTheTextLandsAsWritten()
    {
        var edited = Substituted(Holder, "T:Holder", "second", "second\n            fourth");

        Assert.AreEqual(Lf(""""
            public class Holder
            {
                public string Text = """
                    first
                        second
                        fourth
                    third
                    """;
            }
            """"), edited);
    }

    [TestMethod]
    public void InALiteral_AFindThatMatchesOnlyIgnoringIndentation_IsRefused_ShowingTheWhitespace()
    {
        var result = StructuralEdit.Apply("c-sharp", Holder, "T:Holder", StructuralEdit.Op.Substitute, "x",
                                          new StructuralEdit.Options(Find: "second\nthird"));

        Assert.IsFalse(result.Ok, "nothing is guessed where whitespace is the string's value");
        StringAssert.Contains(result.Message, "character for character");
        StringAssert.Contains(result.Message, "············second", "the lines as they are, every space shown");
        StringAssert.Contains(result.Message, "········third");
    }

    [TestMethod]
    public void InAVerbatimLiteral_TheTextLandsAsWritten()
    {
        const string verbatim = """
            public class Holder
            {
                public string Text = @"first
                second";
            }
            """;

        var edited = Substituted(verbatim, "T:Holder", "    second", "  second");

        Assert.AreEqual(Lf("""
            public class Holder
            {
                public string Text = @"first
              second";
            }
            """), edited);
    }

    [TestMethod]
    public void InAnInterpolatedRawLiteral_TheTextLandsAsWritten()
    {
        const string interpolated = """"
            public class Holder
            {
                public string Text(int x) => $"""
                    first {x}
                        second
                    """;
            }
            """";

        var edited = Substituted(interpolated, "T:Holder", "            second", "        second");

        Assert.AreEqual(Lf(""""
            public class Holder
            {
                public string Text(int x) => $"""
                    first {x}
                    second
                    """;
            }
            """"), edited);
    }

    [TestMethod]
    public void InALiteral_ARegexReplacement_IsItsExpansion_AsItStands()
    {
        var edited = Substituted(Holder, "T:Holder", "( +)second", "$1second\n$1fourth", regex: true);

        Assert.AreEqual(Lf(""""
            public class Holder
            {
                public string Text = """
                    first
                        second
                        fourth
                    third
                    """;
            }
            """"), edited);
    }

    [TestMethod]
    public void AFindReachingIntoALiteralFromCode_IsMatchedAndWrittenCharacterForCharacter()
    {
        var edited = Substituted(Holder, "T:Holder", "Text = \"\"\"\n        first", "Text = \"\"\"\n          first");

        Assert.AreEqual(Lf(""""
            public class Holder
            {
                public string Text = """
                      first
                        second
                    third
                    """;
            }
            """"), edited);
    }

    [TestMethod]
    public void InCode_TextWrittenFlushLeft_LandsIndentedForWhereItGoes()
    {
        const string counter = """
            public class Counter
            {
                private int _count;

                public void Add(int n)
                {
                    _count += n;
                }
            }
            """;

        var edited = Substituted(counter, "T:Counter/M:Add", "_count += n;", "_count += n;\n_count *= 2;");

        StringAssert.Contains(edited, "        _count += n;\n        _count *= 2;\n");
    }

    [TestMethod]
    public void ALiteralOnOneLine_IsCode_SoTextWrittenFlushLeftLandsIndented()
    {
        const string greeter = """
            public class Greeter
            {
                public void Run()
                {
                    Say("hi");
                }

                private static void Say(string s) { }
            }
            """;

        var edited = Substituted(greeter, "T:Greeter/M:Run", "Say(\"hi\");", "Say(\"hi\");\nSay(\"there\");");

        StringAssert.Contains(edited, "        Say(\"hi\");\n        Say(\"there\");\n");
    }

    [TestMethod]
    public void InAFileNoGrammarCovers_TextLandsAtTheMarginOfTheLineItIsFoundOn()
    {
        const string markdown = "- item\n\n    ```\n    code line\n    ```\n";

        var result = StructuralEdit.SubstituteInText(markdown, "code line\nsecond line", new StructuralEdit.Options(Find: "code line"));

        Assert.IsTrue(result.Ok, result.Message);
        Assert.AreEqual("- item\n\n    ```\n    code line\n    second line\n    ```\n", Lf(result.NewText!));
    }

    [TestMethod]
    public void AWholeDeclarationEdit_MovesEveryLineAlike_SoALiteralKeepsItsShape()
    {
        const string outer = """"
            public class Outer
            {
                public class Holder
                {
                    public string Text = """
                        first
                        """;
                }
            }
            """";

        var result = StructuralEdit.Apply("c-sharp", outer, "T:Outer/T:Holder", StructuralEdit.Op.Replace, """"
            public class Holder
            {
                public string Text = """
                    changed
                        deeper
                    """;
            }
            """", new StructuralEdit.Options());

        Assert.IsTrue(result.Ok, result.Message);
        Assert.AreEqual(Lf(""""
            public class Outer
            {
                public class Holder
                {
                    public string Text = """
                        changed
                            deeper
                        """;
                }
            }
            """"), Lf(result.NewText!));
    }

    private const string Attributed = """
        public class Tests
        {
            [TestMethod]
            [CoversNode("x")]
            [CoversNode("y")]
            public void A() { }
        }
        """;

    private static StructuralEdit.Result InFile(string source, string find, string text, bool regex = false, bool all = false) =>
        StructuralEdit.SubstituteInFile("c-sharp", source, text, new StructuralEdit.Options(Find: find, FindIsRegex: regex, AllOccurrences: all));

    private static string SubstitutedInFile(string source, string find, string text, bool regex = false, bool all = false)
    {
        var result = InFile(source, find, text, regex, all);
        Assert.IsTrue(result.Ok, result.Message);
        return Lf(result.NewText!);
    }

    private static string SubstitutedInText(string source, string find, string text)
    {
        var result = StructuralEdit.SubstituteInText(source, text, new StructuralEdit.Options(Find: find));
        Assert.IsTrue(result.Ok, result.Message);
        return Lf(result.NewText!);
    }

    [TestMethod]
    public void ARegexThatRemovesItsLines_TakesTheirIndentationWithThem()
    {
        var edited = SubstitutedInFile(Attributed, @"\[CoversNode\(""[^""]+""\)\]\r?\n", "", regex: true, all: true);

        Assert.AreEqual(Lf("""
            public class Tests
            {
                [TestMethod]
                public void A() { }
            }
            """), edited, "two attributes removed left the method at 12 spaces");
    }

    [TestMethod]
    public void ALiteralFindThatRemovesItsLine_TakesItsIndentationWithIt()
    {
        var edited = SubstitutedInFile(Attributed, "[CoversNode(\"x\")]\n", "");

        StringAssert.Contains(edited, "    [TestMethod]\n    [CoversNode(\"y\")]\n    public void A() { }\n");
    }

    [TestMethod]
    public void AFindThatEmptiesItsLineButLeavesItsBreak_LeavesTheLineBlank()
    {
        var edited = SubstitutedInFile(Attributed, "[CoversNode(\"x\")]", "");

        StringAssert.Contains(edited, "    [TestMethod]\n\n    [CoversNode(\"y\")]\n", "blank, with no indentation left on it");
    }

    [TestMethod]
    public void AFindThatLeavesTextOnItsLine_KeepsTheIndentationInFrontOfIt()
    {
        const string obsolete = """
            public class Old
            {
                [Obsolete] public void A() { }
            }
            """;

        StringAssert.Contains(SubstitutedInFile(obsolete, "[Obsolete] ", ""), "\n    public void A() { }\n");
    }

    private const string Conflicted = """
        <Project>
          <ItemGroup>
        <<<<<<< HEAD
            <ProjectReference Include="A.csproj" />
        =======
            <ProjectReference Include="B.csproj" />
        >>>>>>> feature
          </ItemGroup>
        </Project>
        """;

    private const string Hunk = """
        <<<<<<< HEAD
            <ProjectReference Include="A.csproj" />
        =======
            <ProjectReference Include="B.csproj" />
        >>>>>>> feature
        """;

    private static string Merged(string references) => Lf($"""
        <Project>
          <ItemGroup>
        {references}
          </ItemGroup>
        </Project>
        """);

    [TestMethod]
    public void AConflictHunkFound_TheLinesTheTextKeeps_KeepTheirIndentation()
    {
        var edited = SubstitutedInText(Conflicted, Hunk, "<ProjectReference Include=\"A.csproj\" />\n<ProjectReference Include=\"B.csproj\" />");

        Assert.AreEqual(Merged("    <ProjectReference Include=\"A.csproj\" />\n    <ProjectReference Include=\"B.csproj\" />"), edited);
    }

    [TestMethod]
    public void AConflictHunkFoundFlushLeft_IsPlacedTheSame()
    {
        var flushLeft = string.Join("\n", Hunk.Split('\n').Select(l => l.Trim()));

        var edited = SubstitutedInText(Conflicted, flushLeft, "<ProjectReference Include=\"B.csproj\" />");

        Assert.AreEqual(Merged("    <ProjectReference Include=\"B.csproj\" />"), edited);
    }

    [TestMethod]
    public void ALineWrittenBesideAKeptOne_LandsBesideIt()
    {
        var edited = SubstitutedInText(Conflicted, Hunk,
            "<ProjectReference Include=\"A.csproj\" />\n<ProjectReference Include=\"C.csproj\" />\n<ProjectReference Include=\"B.csproj\" />");

        Assert.AreEqual(Merged("    <ProjectReference Include=\"A.csproj\" />\n    <ProjectReference Include=\"C.csproj\" />\n"
                             + "    <ProjectReference Include=\"B.csproj\" />"), edited);
    }

    [TestMethod]
    public void ATextKeepingNoLineOfAConflict_TakesItsMarginFromTheCodeInside_NotTheMarkers()
    {
        var edited = SubstitutedInText(Conflicted, Hunk, "<ProjectReference Include=\"C.csproj\" />");

        Assert.AreEqual(Merged("    <ProjectReference Include=\"C.csproj\" />"), edited);
    }

    [TestMethod]
    public void InAFileNoGrammarCovers_AFindFromColumn0_KeepsTheIndentationOfTheLinesItKeeps()
    {
        const string markdown = "- item\n\n    ```\n    code line\n    ```\n";

        var edited = SubstitutedInText(markdown, "- item\n\n```\ncode line\n```", "- item\n\n```\ncode line\nsecond line\n```");

        Assert.AreEqual("- item\n\n    ```\n    code line\n    second line\n    ```\n", edited);
    }

    private const string Branch = """
        public class C
        {
            public int M(bool b)
            {
                if (b)
                {
                    return 1;
                }
                return 2;
            }
        }
        """;

    [TestMethod]
    public void AClosingBraceCarriedOverFromTheFind_KeepsItsOwnDepth_AndTheMarginIsTheFirstLines()
    {
        var edited = Substituted(Branch, "T:C/M:M", "return 1;\n}", "return 3;\n}");

        StringAssert.Contains(edited, "        {\n            return 3;\n        }\n        return 2;\n");
    }

    [TestMethod]
    public void LinesAddedAfterKeptOnes_ArePlacedFromTheLastKept_AndKeepTheirOwnShape()
    {
        var edited = Substituted(Branch, "T:C/M:M", "return 1;\n}", "return 1;\n}\nelse\n{\n    return 3;\n}");

        StringAssert.Contains(edited,
            "            return 1;\n        }\n        else\n        {\n            return 3;\n        }\n        return 2;\n");
    }

    [TestMethod]
    public void AnEditThatMovesALineItKeeps_SaysSo()
    {
        const string pushed = """
            public class Tests
            {
                [TestMethod]
                    public void A() { }
            }
            """;

        var result = InFile(pushed, @"(?m)(^    \[[^\r\n]*\]\r?\n)(?: {4}){1,2}(?=    \S)", "$1", regex: true, all: true);

        Assert.IsTrue(result.Ok, result.Message);
        StringAssert.Contains(Lf(result.NewText!), "    [TestMethod]\n    public void A() { }\n");
        Assert.IsTrue(result.Notes.Any(n => n.Contains("changed their indentation") && n.Contains("from 8 to 4")),
                      string.Join(" | ", result.Notes));
    }

    [TestMethod]
    public void ARegexThatMatchesNothing_SaysItIsMatchedAsWritten()
    {
        var result = InFile(Attributed, @"\[Missing\]", "", regex: true);

        Assert.IsFalse(result.Ok);
        StringAssert.Contains(result.Message, "matches nothing");
        StringAssert.Contains(result.Message, "matched as written");
    }
}
