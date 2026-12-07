using Avalonia;
using Avalonia.Media;
using Nexaflow.Features.Hex.Models;
using Nexaflow.Features.Hex.ViewModels;

namespace Nexaflow.Features.Hex.Controls;

/// <summary>
/// The decoded pane: each row's sixteen bytes read with the page's encoding (<see cref="ByteDecoding"/>), one character cell a byte so
/// it lines up row for row and byte for byte with the hex beside it; what the encoding cannot show is a muted dot. It shares the cursor
/// and the selection with the hex pane, and Ctrl+C here copies the bytes as this text.
/// </summary>
public sealed class EvalRenderPanel : HexPanelBase
{
    /// <summary>The margin before the first character.</summary>
    private const double Inset = 4;

    /// <summary>Sixteen cells and a cell of room.</summary>
    protected override double ContentWidth => CharW * 17;

    protected override void RenderRow(DrawingContext context, HexViewModel page, long rowOffset, byte[] bytes, double y)
    {
        var cells = ByteDecoding.Cells(bytes, page.ResolvedEncoding);
        for (int col = 0; col < cells.Length; col++)
            MarkCell(context, page, rowOffset + col, new Rect(col * CharW + Inset - 1, y, CharW + 1, RowH));

        // A row the mono face covers is one run of text. A character outside it is drawn from a fallback face whose advance is its own,
        // which would push every cell after it off its byte — so a row holding one is placed cell by cell.
        if (cells.Any(c => c > MonoFaceCovers))
        {
            for (int col = 0; col < cells.Length; col++)
            {
                if (cells[col] == ByteDecoding.Continuation) continue;
                var brush = cells[col] == ByteDecoding.Unprintable ? Muted : Ink;
                context.DrawText(MakeText(cells[col].ToString(), brush), new Point(col * CharW + Inset, y + 2));
            }
            return;
        }

        var shown = new char[cells.Length];
        for (int col = 0; col < cells.Length; col++)
            shown[col] = cells[col] == ByteDecoding.Continuation ? ' ' : cells[col];

        var text = MakeText(new string(shown), Ink);
        for (int col = 0; col < cells.Length; col++)
            if (cells[col] == ByteDecoding.Unprintable) text.SetForegroundBrush(Muted, col, 1);
        context.DrawText(text, new Point(Inset, y + 2));
    }

    /// <summary>The highest character every face in the mono list draws at the cell's width: Latin-1, where the dot lives too.</summary>
    private const char MonoFaceCovers = 'ÿ';

    protected override long OffsetAt(Point point)
    {
        if (Page is not { } page) return -1;
        EnsureMetrics();
        long row = page.TopRow + (long)(point.Y / RowH);
        int  col = Math.Clamp((int)((point.X - Inset) / CharW), 0, 15);
        return Math.Clamp(row * 16 + col, 0, Math.Max(0, page.Buffer.VirtualLength - 1));
    }

    protected override System.Windows.Input.ICommand CopyKeyCommand(HexViewModel page) => page.CopyTextCommand;
}
