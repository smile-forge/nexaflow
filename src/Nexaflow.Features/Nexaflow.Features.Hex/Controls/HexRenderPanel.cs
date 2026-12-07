using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Nexaflow.Features.Hex.ViewModels;

namespace Nexaflow.Features.Hex.Controls;

/// <summary>
/// The address and hex-bytes columns: an eight-digit address, then sixteen bytes split eight and eight, with the selection filled, the
/// cursor outlined, a zero byte muted and an edited one in the edited colour. Each row's bytes are one run of text, coloured byte by byte,
/// placed on the cell grid <see cref="HexPanelBase"/> measures. Typing hex digits here writes bytes, by the page's edit mode.
/// </summary>
public sealed class HexRenderPanel : HexPanelBase
{
    /// <summary>Character cells before the first byte: the address and two spaces.</summary>
    private const int AddressCells = 10;

    /// <summary>Character cells a byte takes: two digits and a space.</summary>
    private const int ByteCells = 3;

    private double _hexX;   // start of the first byte
    private double _byteW;  // one byte's cells, its trailing space included

    protected override bool SetsRowsInSight => true;

    protected override void OnMetricsChanged()
    {
        _hexX  = CharW * AddressCells;
        _byteW = CharW * ByteCells;
    }

    /// <summary>The address, sixteen bytes with the gap between the halves, a cell's margin and the rule.</summary>
    protected override double ContentWidth => _hexX + _byteW * 16 + CharW * 2;

    /// <summary>Where the byte in column <paramref name="col"/> starts: one cell further for the second eight.</summary>
    private double ByteX(int col) => _hexX + col * _byteW + (col >= 8 ? CharW : 0);

    // ── Paint ─────────────────────────────────────────────────────────────────

    protected override void RenderFrame(DrawingContext context, HexViewModel page)
    {
        if (RulePen is not { } rule) return;
        double x = Math.Round(ByteX(15) + _byteW + CharW) + 0.5;
        context.DrawLine(rule, new Point(x, 0), new Point(x, Bounds.Height));
    }

    protected override void RenderRow(DrawingContext context, HexViewModel page, long rowOffset, byte[] bytes, double y)
    {
        context.DrawText(MakeText(rowOffset.ToString("X8"), Muted), new Point(CharW, y + 2));

        // One run for the row's bytes: two digits and a space each, and one more space between the halves — in a monospace face that
        // puts every byte on its cell.
        var cells = new char[bytes.Length * ByteCells + (bytes.Length > 8 ? 1 : 0)];
        Array.Fill(cells, ' ');
        for (int col = 0; col < bytes.Length; col++)
        {
            long offset = rowOffset + col;
            MarkCell(context, page, offset, new Rect(ByteX(col) - 1, y, _byteW - 1, RowH));

            int at = TextIndex(col);
            if (offset == page.CursorOffset && page.PendingNibble >= 0)
            {
                cells[at]     = "0123456789ABCDEF"[page.PendingNibble];
                cells[at + 1] = '_';
            }
            else
            {
                cells[at]     = "0123456789ABCDEF"[bytes[col] >> 4];
                cells[at + 1] = "0123456789ABCDEF"[bytes[col] & 0xF];
            }
        }

        var text = MakeText(new string(cells), Ink);
        for (int col = 0; col < bytes.Length; col++)
        {
            var brush = page.Buffer.IsEdited(rowOffset + col) ? EditedBrush ?? Ink
                      : bytes[col] == 0                       ? Muted
                      : null;
            if (brush is not null) text.SetForegroundBrush(brush, TextIndex(col), 2);
        }
        context.DrawText(text, new Point(_hexX, y + 2));
    }

    private static int TextIndex(int col) => col * ByteCells + (col >= 8 ? 1 : 0);

    // ── Pointer ───────────────────────────────────────────────────────────────

    /// <summary>The byte under the point. A press in the address column lands on its row's first byte.</summary>
    protected override long OffsetAt(Point point)
    {
        if (Page is not { } page) return -1;
        EnsureMetrics();
        long row  = page.TopRow + (long)(point.Y / RowH);
        double relX = point.X - _hexX;

        int col;
        if (relX < 0)                       col = 0;
        else if (relX > _byteW * 8 + CharW) col = 8 + (int)((relX - _byteW * 8 - CharW) / _byteW);
        else                                col = (int)(relX / _byteW);

        long offset = row * 16 + Math.Clamp(col, 0, 15);
        return Math.Clamp(offset, 0, Math.Max(0, page.Buffer.VirtualLength - 1));
    }

    // ── Keyboard ──────────────────────────────────────────────────────────────

    /// <summary>A hex digit typed here goes to the page, which holds the first of a pair and writes the byte on the second.</summary>
    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (e.Handled || Page is not { } page || e.Text is not { Length: 1 } typed) return;
        if (page.TypeHexDigit(typed[0])) e.Handled = true;
    }

    protected override System.Windows.Input.ICommand CopyKeyCommand(HexViewModel page) => page.CopyHexCommand;
}
