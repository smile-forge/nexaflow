using Nexaflow.Features.Common;
using Nexaflow.Features.Hex.Models;
using Nexaflow.Features.Hex.ViewModels;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;
using Nexaflow.Tests.Fixtures;
using NSubstitute;
using System.IO;
using System.Text;

namespace Nexaflow.Tests.Features.Viewers.Hex;

/// <summary>
/// What the hex page's bytes mean, apart from any view: how the decoded pane reads them (one cell a byte, whatever the encoding), what a
/// byte-order mark says, how a typed offset is read, and what a copy places — plus the typing the page takes over from its view, a digit
/// at a time.
/// </summary>
[TestClass]
[CoversNode("hex-eval-pane")]
[CoversNode("hex-encoding")]
[CoversNode("hex-copy")]
public class HexModelTests
{
    [TestMethod, TestCategory("Unit")]
    public void ASCII_ShowsPrintableBytes_AndADotForTheRest()
        => CollectionAssert.AreEqual("A·z·".ToCharArray(), ByteDecoding.Cells([0x41, 0x00, 0x7A, 0x7F], HexEncoding.Ascii));

    [TestMethod, TestCategory("Unit")]
    public void UTF8_PutsACharacterOnItsFirstByte_AndKeepsEveryByteACell()
    {
        var bytes = Encoding.UTF8.GetBytes("é!");   // C3 A9 21
        var cells = ByteDecoding.Cells(bytes, HexEncoding.Utf8);

        Assert.AreEqual(3, cells.Length, "a cell a byte, so the pane lines up with the hex");
        Assert.AreEqual('é', cells[0]);
        Assert.AreEqual(ByteDecoding.Continuation, cells[1]);
        Assert.AreEqual('!', cells[2]);
        Assert.AreEqual("é!", ByteDecoding.Text(bytes, HexEncoding.Utf8), "a copy leaves the padding cells out");
    }

    [TestMethod, TestCategory("Unit")]
    public void UTF8_ABrokenSequence_IsADot_NotAGuess()
        => CollectionAssert.AreEqual(new[] { ByteDecoding.Unprintable, 'A' }, ByteDecoding.Cells([0xC3, 0x41], HexEncoding.Utf8));

    [TestMethod, TestCategory("Unit")]
    public void UTF16_ReadsUnitsInTheirByteOrder_AndAnOddLastByteIsADot()
    {
        CollectionAssert.AreEqual(new[] { 'H', ByteDecoding.Continuation, ByteDecoding.Unprintable },
                                  ByteDecoding.Cells([0x48, 0x00, 0x41], HexEncoding.Utf16LE));
        Assert.AreEqual("H", ByteDecoding.Text([0x00, 0x48], HexEncoding.Utf16BE));
    }

    [TestMethod, TestCategory("Unit")]
    public void TheSniff_ReadsAByteOrderMark_AndFallsBackToASCII()
    {
        Assert.AreEqual(HexEncoding.Utf8,    ByteDecoding.Sniff([0xEF, 0xBB, 0xBF, 0x41], 4));
        Assert.AreEqual(HexEncoding.Utf16LE, ByteDecoding.Sniff([0xFF, 0xFE, 0x41, 0x00], 4));
        Assert.AreEqual(HexEncoding.Utf16BE, ByteDecoding.Sniff([0xFE, 0xFF, 0x00, 0x41], 4));
        Assert.AreEqual(HexEncoding.Ascii,   ByteDecoding.Sniff([0xEF, 0xBB], 2), "two bytes of a three-byte mark are not one");
        Assert.AreEqual(HexEncoding.Ascii,   ByteDecoding.Sniff([0x41], 1));
    }

    [TestMethod, TestCategory("Unit")]
    public void TheGoToBox_ReadsHexFirst_ThenDecimal()
    {
        Assert.IsTrue(ByteOffsets.TryParseTyped("1A", out var hex));
        Assert.AreEqual(0x1A, hex);
        Assert.IsTrue(ByteOffsets.TryParseTyped("0x10", out var prefixed));
        Assert.AreEqual(0x10, prefixed);
        Assert.IsTrue(ByteOffsets.TryParseTyped("", out var empty));
        Assert.AreEqual(0, empty, "an empty box goes to the start");
        Assert.IsFalse(ByteOffsets.TryParseTyped("zz", out _));
    }

    [TestMethod, TestCategory("Unit")]
    public void AToolArgument_IsDecimalUnlessItSaysHex_AndBareHexAsALastResort()
    {
        Assert.IsTrue(ByteOffsets.TryParseArgument("256", out var dec));
        Assert.AreEqual(256, dec);
        Assert.IsTrue(ByteOffsets.TryParseArgument("0x100", out var hex));
        Assert.AreEqual(256, hex);
        Assert.IsTrue(ByteOffsets.TryParseArgument("FF", out var bare));
        Assert.AreEqual(255, bare);
    }

    [TestMethod, TestCategory("Unit")]
    public void HexPairs_AreWhatFindAndOverwriteTakeBack()
    {
        var pairs = ByteDump.Pairs([0xDE, 0xAD, 0xBE, 0xEF]);
        Assert.AreEqual("DE AD BE EF", pairs);
        CollectionAssert.AreEqual(new byte[] { 0xDE, 0xAD, 0xBE, 0xEF }, BytePattern.Parse(pairs, type: null));
    }

    [TestMethod, TestCategory("Unit")]
    public void TheEncodingChoices_OfferEveryEncoding()
        => CollectionAssert.AreEquivalent(Enum.GetValues<HexEncoding>(), HexEncodingOption.All.Select(o => o.Encoding).ToArray());

    // ── The page ──────────────────────────────────────────────────────────────

    private static async Task<(HexViewModel Page, List<string> Copied, IShellServices Shell)> PageOverAsync(byte[] bytes)
    {
        var path = TestTemp.CreateFile(".bin");
        File.WriteAllBytes(path, bytes);

        var shell     = Substitute.For<IShellServices>();
        var clipboard = Substitute.For<IShellClipboard>();
        var copied    = new List<string>();
        clipboard.WriteAsync(Arg.Any<IDragPayload>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            copied.Add((string)call.Arg<IDragPayload>().Read(DragKinds.Text)!);
            return Task.FromResult(true);
        });
        shell.Clipboard.Returns(clipboard);

        var page = new HexViewModel(path, shell, VirtualFileSystem.Instance);
        await page.Loaded;
        return (page, copied, shell);
    }

    [TestMethod, TestCategory("Unit")]
    public async Task Copying_PlacesTheSelectionAsHexAsTextOrItsOffset_AndTheCursorByteWithNoSelection()
    {
        var (page, copied, _) = await PageOverAsync("ABCDEF"u8.ToArray());
        using var owned = page;

        page.SetCursor(2);
        await page.CopyHexCommand.ExecuteAsync(null);
        page.SetSelection(1, 3);
        await page.CopyHexCommand.ExecuteAsync(null);
        await page.CopyTextCommand.ExecuteAsync(null);
        await page.CopyOffsetCommand.ExecuteAsync(null);

        CollectionAssert.AreEqual(new[] { "43", "42 43 44", "BCD", "0x1" }, copied);
    }

    [TestMethod, TestCategory("Unit")]
    public async Task ASelectionPastTheCopyLimit_IsRefusedWithAReason_NotCut()
    {
        var (page, copied, shell) = await PageOverAsync(new byte[HexViewModel.CopyLimit + 1]);
        using var owned = page;

        page.SelectAllCommand.Execute(null);
        await page.CopyHexCommand.ExecuteAsync(null);

        Assert.AreEqual(0, copied.Count, "nothing half-copied");
        shell.Received(1).ShowError(Arg.Any<string>());
    }

    [TestMethod, TestCategory("Unit")]
    public async Task TypedDigits_WriteAByteAPair_InInsertMode_BeforeTheCursor()
    {
        var (page, _, _) = await PageOverAsync([0x00, 0x01]);
        using var owned = page;
        page.SetModeInsertCommand.Execute(null);
        page.SetCursor(1);

        Assert.IsFalse(page.TypeHexDigit('g'), "not a hex digit: left for whatever else wants the key");
        Assert.IsTrue(page.TypeHexDigit('a'));
        Assert.AreEqual(2, page.Buffer.VirtualLength, "one digit writes nothing yet");
        Assert.IsTrue(page.TypeHexDigit('B'));

        CollectionAssert.AreEqual(new byte[] { 0x00, 0xAB, 0x01 }, page.Buffer.ReadRange(0, 3));
        Assert.AreEqual(-1, page.PendingNibble);

        page.SetModeReadOnlyCommand.Execute(null);
        Assert.IsFalse(page.TypeHexDigit('1'), "a read-only page takes no digits");
        Assert.IsFalse(page.DeleteAtCursor(), "nor deletes");
    }

    [TestMethod, TestCategory("Unit")]
    public async Task MovingTheCursor_DropsAHalfTypedByte()
    {
        var (page, _, _) = await PageOverAsync(new byte[64]);
        using var owned = page;
        page.SetModeOverwriteCommand.Execute(null);
        page.SetCursor(0);

        page.TypeHexDigit('7');
        page.MoveCursor(20, extend: false);

        Assert.AreEqual(-1, page.PendingNibble);
        Assert.AreEqual(0, page.Buffer.ReadByte(0), "the half byte was never written");
    }

    [TestMethod, TestCategory("Unit")]
    public async Task TheScrollBarPosition_IsClampedLikeAScroll()
    {
        var (page, _, _) = await PageOverAsync(new byte[16 * 100]);
        using var owned = page;
        page.VisibleRowCount = 10;

        page.ScrollPosition = 1_000;
        Assert.AreEqual(90, page.TopRow, "past the end lands on the last screen");
        Assert.AreEqual(90, page.ScrollMaximum);
        page.ScrollPosition = 12.6;
        Assert.AreEqual(13, page.TopRow);
    }
}
