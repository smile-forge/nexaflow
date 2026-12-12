using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Odt.Stages;

namespace Nexaflow.Markdown.Layout.Odt;

/// <summary>A form's controls, drawn where the document's shapes show them: as a page printed with the form filled in shows each.</summary>
public sealed partial class OdtBuilder
{
    private const uint ControlEdge = 0xFF808080;
    private const uint ControlPaper = 0xFFFFFFFF;
    private const uint ButtonFace = 0xFFDDDDDD;
    private const uint ChosenOption = 0xFFCCE4F7;

    /// <summary>
    /// A form's control <paramref name="width"/> by <paramref name="height"/>: a field, a list and a picture boxed on white with what is in
    /// them; a button raised with its label in the middle; a check box or a radio button with its mark and its label beside it; a label as its
    /// words; a group as a box its label opens.
    /// </summary>
    private void Controlled(LayoutBuilder into, ContentPart part, OdtControl control, double width, double height)
    {
        var k = K;
        var pad = 2 * k;
        var edge = Medium.Stroke(Ink(ControlEdge), Math.Max(0.75, 0.75 * k));
        var box = new LayoutRect(0, 0, Math.Max(width, 1), Math.Max(height, 1));
        var (_, tall) = FaceMetrics(control.Words);
        var middle = Math.Max(0, (height - tall) / 2);

        switch (control.Kind)
        {
            case OdtControlKind.Field:
            case OdtControlKind.Picture:
                into.Draw(new GeometryMark(Medium.Rectangle(box), Ink(ControlPaper), edge));
                ControlWords(into, part, control.Shown, control.Words, pad, middle);
                break;

            case OdtControlKind.Area:
            {
                into.Draw(new GeometryMark(Medium.Rectangle(box), Ink(ControlPaper), edge));
                var y = pad;
                foreach (var line in control.Shown.Split('\n'))
                {
                    if (y + tall > height) break;
                    ControlWords(into, part, line.TrimEnd('\r'), control.Words, pad, y);
                    y += tall;
                }

                break;
            }

            case OdtControlKind.Drop:
            {
                into.Draw(new GeometryMark(Medium.Rectangle(box), Ink(ControlPaper), edge));

                // The button that drops it down, and its arrow.
                var button = Math.Min(height, width / 2);
                into.Draw(new GeometryMark(Medium.Rectangle(new LayoutRect(width - button, 0, button, height)), Ink(ButtonFace), edge));
                var arrow = Medium.Outline();
                arrow.Begin(new LayoutPoint(width - (button * 0.7), (height * 0.4)));
                arrow.LineTo(new LayoutPoint(width - (button * 0.3), (height * 0.4)));
                arrow.LineTo(new LayoutPoint(width - (button * 0.5), (height * 0.62)));
                into.Draw(new GeometryMark(arrow.Close(), Ink(Black), null));

                ControlWords(into, part, control.Shown, control.Words, pad, middle);
                break;
            }

            case OdtControlKind.List:
            {
                into.Draw(new GeometryMark(Medium.Rectangle(box), Ink(ControlPaper), edge));
                var y = 0.0;
                foreach (var (said, chosen) in control.Options)
                {
                    if (y + tall > height) break;
                    if (chosen) into.Draw(new WashMark(new LayoutRect(1, y, Math.Max(width - 2, 1), tall), Ink(ChosenOption)));
                    ControlWords(into, part, said, control.Words, pad, y);
                    y += tall;
                }

                break;
            }

            case OdtControlKind.Button:
            {
                into.Draw(new GeometryMark(Medium.Rectangle(box), Ink(ButtonFace), edge));
                var wide = control.Shown.Length == 0 ? 0 : Medium.Shape(control.Shown, Face(control.Words), Size(control.Words), Ink(Black)).Width;
                ControlWords(into, part, control.Shown, control.Words, Math.Max(pad, (width - wide) / 2), middle);
                break;
            }

            case OdtControlKind.Check:
            case OdtControlKind.Choice:
            {
                var side = Math.Min(Math.Max(tall * 0.75, 6 * k), height);
                var top = Math.Max(0, (height - side) / 2);
                var mark = new LayoutRect(pad / 2, top, side, side);

                if (control.Kind == OdtControlKind.Check)
                {
                    into.Draw(new GeometryMark(Medium.Rectangle(mark), Ink(ControlPaper), edge));
                    if (control.Chosen)
                    {
                        var tick = Medium.Stroke(Ink(Black), Math.Max(0.75, side / 10));
                        into.Draw(new GeometryMark(Medium.Line(new LayoutPoint(mark.X + 2, mark.Y + 2), new LayoutPoint(mark.Right - 2, mark.Bottom - 2)), null, tick));
                        into.Draw(new GeometryMark(Medium.Line(new LayoutPoint(mark.Right - 2, mark.Y + 2), new LayoutPoint(mark.X + 2, mark.Bottom - 2)), null, tick));
                    }
                }
                else
                {
                    into.Draw(new GeometryMark(Medium.Ellipse(mark), Ink(ControlPaper), edge));
                    if (control.Chosen)
                    {
                        var dot = side * 0.25;
                        into.Draw(new GeometryMark(Medium.Ellipse(new LayoutRect(mark.X + dot, mark.Y + dot, side - (2 * dot), side - (2 * dot))), Ink(Black), null));
                    }
                }

                ControlWords(into, part, control.Shown, control.Words, mark.Right + pad, middle);
                break;
            }

            case OdtControlKind.Label:
                ControlWords(into, part, control.Shown, control.Words, 0, 0);
                break;

            case OdtControlKind.Group:
            {
                var half = tall / 2;
                into.Draw(new GeometryMark(Medium.Rectangle(new LayoutRect(0, half, box.Width, Math.Max(box.Height - half, 1))), null, edge));

                if (control.Shown.Length > 0)
                {
                    // The label breaks the box's top edge where it is written.
                    var wide = Medium.Shape(control.Shown, Face(control.Words), Size(control.Words), Ink(Black)).Width;
                    into.Draw(new WashMark(new LayoutRect(pad * 2, 0, wide + pad, tall), Ink(Paper)));
                    ControlWords(into, part, control.Shown, control.Words, (pad * 2) + (pad / 2), 0);
                }

                break;
            }
        }
    }

    /// <summary><paramref name="said"/> set in <paramref name="look"/> as one run, its line's top at <paramref name="top"/> — read, never written in.</summary>
    private void ControlWords(LayoutBuilder into, ContentPart part, string said, OdtRunLook look, double x, double top)
    {
        if (said.Length == 0) return;

        var group = SetGroup(new Run(RunKind.Words, said, part, look, Maps: false), 0, said.Length);
        group.X = x;
        Drawn(into, group, top + FaceMetrics(look).Baseline, null);
    }
}
