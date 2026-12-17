using Nexaflow.Fonts;
using Nexaflow.Tests.Fixtures;
using static Nexaflow.Tests.Components.Fonts.FontTableWriter;

namespace Nexaflow.Tests.Components.Fonts;

/// <summary>
/// A CFF glyph's outline (<see cref="FontOutlines"/> over a CFF program): its Type 2 charstring run — every path operator, flex among
/// them; the width before the first and the stems' hint masks passed over; subroutines, local and global, by their bias; the arithmetic
/// and storage operators; a four-argument <c>endchar</c> composing an accented glyph through the charset — and a CID-keyed program's
/// glyphs calling the subroutines of the font FDSelect gives each. A program that does not run as it should draws nothing, and never hangs.
/// </summary>
[TestClass]
[CoversNode("fonts-library")]
public class CompactFontOutlineTests
{
    private static readonly byte[] Square =
        CharString(0, 0, Op.RMoveTo, 100, 0, Op.RLineTo, 0, 100, Op.RLineTo, -100, 0, Op.RLineTo, Op.EndChar);

    private static readonly byte[] Triangle = CharString(0, 0, Op.RMoveTo, 20, 0, Op.RLineTo, -10, 20, Op.RLineTo, Op.EndChar);

    private static readonly byte[] Nothing = CharString(Op.EndChar);

    private static FontOutlines Read(byte[] cff, int unitsPerEm = 1000) =>
        FontOutlines.Read(Tables(("head", Head(unitsPerEm)), ("CFF ", cff))) ?? throw new AssertFailedException("the program was not read");

    private static string Outline(byte[] charString, byte[][]? localSubrs = null, byte[][]? globalSubrs = null) =>
        OutlineText.Of(Read(Cff([Nothing, charString], localSubrs, globalSubrs)).Glyph(1));

    [TestMethod]
    public void MovesAndLines_DrawAFigure() =>
        Assert.AreEqual("M0,0 L100,0 L100,100 L0,100 Z", Outline(Square));

    [TestMethod]
    public void TheWidthBeforeTheFirstOperator_IsPassedOver()
    {
        Assert.AreEqual("M100,100 L150,100 Z", Outline(CharString(500, 100, 100, Op.RMoveTo, 50, Op.HLineTo, Op.EndChar)));
        Assert.AreEqual("M100,0 L100,50 Z", Outline(CharString(500, 100, Op.HMoveTo, 50, Op.VLineTo, Op.EndChar)));
        Assert.AreEqual("M0,100 L50,100 Z", Outline(CharString(500, 100, Op.VMoveTo, 50, Op.HLineTo, Op.EndChar)));
    }

    [TestMethod]
    public void AlternatingLines_TurnAtEachStep() =>
        Assert.AreEqual("M0,0 L10,0 L10,20 L40,20 L40,60 Z", Outline(CharString(0, 0, Op.RMoveTo, 10, 20, 30, 40, Op.HLineTo, Op.EndChar)));

    [TestMethod]
    public void AHintMask_IsPassedOver_ByTheStemsDeclaredBeforeIt()
    {
        // Three stems (two declared, one implied by the mask's operands) take one mask byte; nine take two. Each mask byte here would
        // read as an operator if it were not passed over.
        Assert.AreEqual("M100,100 L150,100 L150,150 Z", Outline(CharString(
            10, 20, 30, 40, Op.HStemHm, 50, 60, Op.HintMask, new byte[] { 0x0E },
            100, 100, Op.RMoveTo, 50, 0, Op.RLineTo, Op.HintMask, new byte[] { 0x0E }, 0, 50, Op.RLineTo, Op.EndChar)));
        Assert.AreEqual("M0,0 L10,0 Z", Outline(CharString(
            1, 2, 3, 4, 5, 6, 7, 8, 9, 10, Op.HStem, 1, 2, 3, 4, 5, 6, 7, 8, Op.VStemHm, Op.CntrMask, new byte[] { 0x0E, 0x0E },
            0, 0, Op.RMoveTo, 10, 0, Op.RLineTo, Op.EndChar)));
    }

    [TestMethod]
    public void Subroutines_AreCalledByTheirNumberLessTheBias()
    {
        var local = CharString(50, 0, Op.RLineTo, Op.Return);
        var global = CharString(0, 50, Op.RLineTo);

        Assert.AreEqual("M0,0 L50,0 L50,50 Z",
            Outline(CharString(0, 0, Op.RMoveTo, -107, Op.CallSubr, -107, Op.CallGSubr, Op.EndChar), [local], [global]));

        var many = Enumerable.Repeat(CharString(Op.Return), 1240).ToArray();
        many[5] = local;
        Assert.AreEqual("M0,0 L50,0 Z", Outline(CharString(0, 0, Op.RMoveTo, 5 - 1131, Op.CallSubr, Op.EndChar), many));
    }

    [TestMethod]
    public void Curves_FollowTheirOperators()
    {
        Assert.AreEqual("M0,0 C10,20 40,60 90,120 Z", Outline(CharString(0, 0, Op.RMoveTo, 10, 20, 30, 40, 50, 60, Op.RRCurveTo, Op.EndChar)));
        Assert.AreEqual("M0,0 C10,0 30,30 30,70 C30,120 90,190 170,195 Z",
            Outline(CharString(0, 0, Op.RMoveTo, 10, 20, 30, 40, 50, 60, 70, 80, 5, Op.HVCurveTo, Op.EndChar)));
        Assert.AreEqual("M0,0 C0,10 20,40 70,40 Z", Outline(CharString(0, 0, Op.RMoveTo, 10, 20, 30, 50, Op.VHCurveTo, Op.EndChar)));
        Assert.AreEqual("M0,0 C10,5 30,35 70,35 Z", Outline(CharString(0, 0, Op.RMoveTo, 5, 10, 20, 30, 40, Op.HHCurveTo, Op.EndChar)));
        Assert.AreEqual("M0,0 C5,10 25,40 25,80 Z", Outline(CharString(0, 0, Op.RMoveTo, 5, 10, 20, 30, 40, Op.VVCurveTo, Op.EndChar)));
        Assert.AreEqual("M0,0 C10,20 40,60 90,120 L100,120 Z",
            Outline(CharString(0, 0, Op.RMoveTo, 10, 20, 30, 40, 50, 60, 10, 0, Op.RCurveLine, Op.EndChar)));
        Assert.AreEqual("M0,0 L10,0 C20,20 50,60 100,120 Z",
            Outline(CharString(0, 0, Op.RMoveTo, 10, 0, 10, 20, 30, 40, 50, 60, Op.RLineCurve, Op.EndChar)));
    }

    [TestMethod]
    public void Flexes_DrawTwoCurves()
    {
        Assert.AreEqual("M0,0 C10,20 40,60 90,120 C160,200 250,300 360,420 Z",
            Outline(CharString(0, 0, Op.RMoveTo, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110, 120, 50, Op.Flex, Op.EndChar)));
        Assert.AreEqual("M0,0 C10,0 30,30 70,30 C120,30 180,0 250,0 Z",
            Outline(CharString(0, 0, Op.RMoveTo, 10, 20, 30, 40, 50, 60, 70, Op.HFlex, Op.EndChar)));
        Assert.AreEqual("M0,0 C10,1 20,2 30,3 C40,4 50,5 57,0 Z",
            Outline(CharString(0, 0, Op.RMoveTo, 10, 1, 10, 1, 10, 1, 10, 1, 10, 1, 7, Op.Flex1, Op.EndChar)));
        Assert.AreEqual("M0,0 C10,5 30,10 40,10 C50,10 60,5 70,0 Z",
            Outline(CharString(0, 0, Op.RMoveTo, 10, 5, 20, 5, 10, 10, 10, -5, 10, Op.HFlex1, Op.EndChar)));
    }

    [TestMethod]
    public void ArithmeticAndStorage_ComputeTheOperands() =>
        Assert.AreEqual("M0,0 L90,0 L97,0 L100,1 L105,2 L106,2 L106,-2 L108,0 L109,0 L110,0 Z", Outline(CharString(
            0, 0, Op.RMoveTo,
            10, 20, Op.Add, 3, Op.Mul, 0, Op.RLineTo,
            7, 0, Op.Put, 0, Op.Get, 0, Op.RLineTo,
            1, 2, 3, 3, 1, Op.Roll, Op.Drop, Op.RLineTo,
            5, 6, 1, Op.Index, Op.Sub, Op.RLineTo,
            1, 2, 3, 4, Op.IfElse, 0, Op.RLineTo,
            -4, Op.Abs, Op.Neg, 0, Op.Exch, Op.RLineTo,
            16, Op.Sqrt, 2, Op.Div, Op.Dup, Op.Neg, Op.Exch, Op.Neg, Op.Neg, Op.Exch, Op.Neg, Op.RLineTo,
            1, 1, Op.Eq, 0, Op.RLineTo,
            1, 0, Op.Or, 1, 0, Op.And, Op.Not, Op.Sub, Op.Abs, Op.Dup, Op.Sub, 1, Op.Exch, Op.RLineTo,
            Op.EndChar)));

    [TestMethod]
    public void FourArgumentEndchar_DrawsTheBase_AndTheAccentOverIt_ByThePredefinedCharset()
    {
        // ISOAdobe names glyph n by string n: 'A' (standard code 65) is string 34, 'acute' (code 194) string 125.
        var glyphs = Enumerable.Repeat(Nothing, 126).ToArray();
        glyphs[34] = Square;
        glyphs[125] = Triangle;
        glyphs[1] = CharString(600, 40, 100, 65, 194, Op.EndChar);

        Assert.AreEqual("M0,0 L100,0 L100,100 L0,100 Z M40,100 L60,100 L50,120 Z", OutlineText.Of(Read(Cff(glyphs)).Glyph(1)));
    }

    [TestMethod]
    public void FourArgumentEndchar_FindsItsGlyphs_ThroughTheProgramsOwnCharset()
    {
        byte[][] glyphs = [Nothing, Square, Triangle, CharString(40, 100, 65, 194, Op.EndChar)];
        const string Accented = "M0,0 L100,0 L100,100 L0,100 Z M40,100 L60,100 L50,120 Z";

        // Format 0 names each glyph after .notdef; format 1 names runs, here 'A' then 'acute' then one more.
        Assert.AreEqual(Accented, OutlineText.Of(Read(Cff(glyphs, charset: [0, 0, 34, 0, 125, 1, 44])).Glyph(3)));
        Assert.AreEqual(Accented, OutlineText.Of(Read(Cff(glyphs, charset: [1, 0, 34, 0, 0, 125, 1])).Glyph(3)));
        Assert.AreEqual(Accented, OutlineText.Of(Read(Cff(glyphs, charset: [2, 0, 34, 0, 0, 0, 125, 0, 1])).Glyph(3)));
    }

    [TestMethod]
    public void ACidKeyedGlyph_CallsTheSubroutinesOfItsOwnFont()
    {
        var calling = CharString(0, 0, Op.RMoveTo, -107, Op.CallSubr, Op.EndChar);
        byte[][][] fonts = [[CharString(100, 0, Op.RLineTo, Op.Return)], [CharString(0, 100, Op.RLineTo, Op.Return)]];
        byte[][] glyphs = [Nothing, calling, calling, calling];

        foreach (var select in new[] { FontSelect3(4, (0, 0), (2, 1)), FontSelect0(0, 0, 1, 1) })
        {
            var outlines = Read(CidCff(glyphs, fonts, select));
            Assert.AreEqual("M0,0 L100,0 Z", OutlineText.Of(outlines.Glyph(1)));
            Assert.AreEqual("M0,0 L0,100 Z", OutlineText.Of(outlines.Glyph(3)));
        }
    }

    [TestMethod]
    public void TheFontMatrix_TakesPointsToEms()
    {
        var outlines = Read(Cff([Square], fontMatrix: [0.002, 0, 0, 0.002, 0, 0]));

        Assert.AreEqual("M0,0 L200,0 L200,200 L0,200 Z", OutlineText.Of(outlines.Glyph(0)));
    }

    [TestMethod]
    public void AProgramThatDoesNotRunAsItShould_DrawsNothing()
    {
        var self = CharString(0, 0, Op.RMoveTo, 10, 0, Op.RLineTo, -107, Op.CallSubr, Op.Return);
        Assert.AreEqual("", Outline(CharString(0, 0, Op.RMoveTo, -107, Op.CallSubr, Op.EndChar), [self]), "a subroutine calling itself");
        Assert.AreEqual("", Outline(CharString([.. Enumerable.Repeat<object>(1, 49), Op.EndChar])), "the stack overflowing");
        Assert.AreEqual("", Outline(CharString(0, 0, Op.RMoveTo, 10, 0, Op.RLineTo, 3, Op.CallSubr, Op.EndChar)), "a call to no subroutine");
        Assert.AreEqual("", Outline(CharString(0, 0, Op.RMoveTo, 10, 0, Op.RLineTo, new byte[] { 2 }, Op.EndChar)), "a reserved operator");
        Assert.AreEqual("", Outline(CharString(0, 0, Op.RMoveTo, 10, 0, Op.RLineTo, Op.Add, Op.EndChar)), "an empty stack read");
        Assert.AreEqual("", Outline(CharString(40, 100, 65, 194, Op.EndChar)), "an accent the program does not have");
        Assert.IsEmpty(Read(Cff([Square])).Glyph(7), "a glyph beyond the program");
    }

    [TestMethod]
    public void AProgramThatDoesNotRead_GivesNoOutlines()
    {
        var program = Cff([Nothing, Square]);
        var tooNew = (byte[])program.Clone();
        tooNew[0] = 2;

        Assert.IsNull(FontOutlines.Read(Tables(("head", Head(1000)), ("CFF ", tooNew))), "a CFF2 program");
        for (var length = 0; length < program.Length - 1; length += 7)
        {
            var cut = FontOutlines.Read(Tables(("head", Head(1000)), ("CFF ", program[..length])));
            if (cut is not null) _ = cut.Glyph(1);
        }
    }
}
