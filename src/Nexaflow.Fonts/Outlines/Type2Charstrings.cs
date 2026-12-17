namespace Nexaflow.Fonts;

/// <summary>
/// Runs a glyph's Type 2 charstring (Adobe Technical Note #5177) and draws what it draws: every path operator, flex among them; the
/// stems and hint masks counted only so their bytes are passed over; subroutines, local and global; the arithmetic and storage operators;
/// and a four-argument <c>endchar</c>, which draws a base glyph and an accent over it. The stack, the call depth and the work a glyph may
/// take are bounded, so a malformed program draws nothing rather than hanging.
/// </summary>
internal sealed class Type2Charstrings
{
    private const int MaxStack = 48;
    private const int MaxDepth = 10;
    private const int MaxOperations = 200_000;
    private const int TransientSize = 32;

    private readonly CompactFontProgram _program;
    private readonly ContourSink _sink;
    private readonly double _offsetX;
    private readonly double _offsetY;
    private readonly int _composeDepth;
    private readonly double[] _stack = new double[MaxStack];
    private readonly double[] _transient = new double[TransientSize];
    private readonly Random _random;
    private CffIndex _localSubrs;
    private int _count;
    private double _x;
    private double _y;
    private int _stems;
    private bool _widthRead;
    private bool _ended;
    private int _operations;

    private Type2Charstrings(CompactFontProgram program, ContourSink sink, double offsetX, double offsetY, int composeDepth, ushort glyph)
    {
        _program = program;
        _sink = sink;
        _offsetX = offsetX;
        _offsetY = offsetY;
        _composeDepth = composeDepth;
        _random = new Random(glyph);
    }

    /// <summary>
    /// Draws <paramref name="glyph"/> into <paramref name="sink"/>, in the program's units; false where its charstring does not run as one
    /// should, and what it drew should not be shown.
    /// </summary>
    public static bool Draw(CompactFontProgram program, ushort glyph, ContourSink sink) => Draw(program, glyph, sink, 0, 0, 0);

    private static bool Draw(CompactFontProgram program, ushort glyph, ContourSink sink, double offsetX, double offsetY, int composeDepth)
    {
        if (glyph >= program.GlyphCount || composeDepth > 1) return false;

        var run = new Type2Charstrings(program, sink, offsetX, offsetY, composeDepth, glyph) { _localSubrs = program.LocalSubrs(glyph) };
        try
        {
            run.Execute(program.CharString(glyph), 0);
            sink.Close();
            return true;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    private void Execute(ReadOnlySpan<byte> code, int depth)
    {
        if (depth > MaxDepth) throw new InvalidDataException("Subroutines nest too deeply.");

        for (var at = 0; at < code.Length && !_ended;)
        {
            if (++_operations > MaxOperations) throw new InvalidDataException("The charstring runs too long.");

            int b = code[at++];
            if (b == 28)
            {
                if (at + 2 > code.Length) throw new InvalidDataException("A number runs past the charstring.");
                Push((short)((code[at] << 8) | code[at + 1]));
                at += 2;
            }
            else if (b >= 32)
            {
                if (b <= 246) Push(b - 139);
                else if (b == 255)
                {
                    if (at + 4 > code.Length) throw new InvalidDataException("A number runs past the charstring.");
                    Push(SfntBytes.I32(code, at) / 65536.0);
                    at += 4;
                }
                else
                {
                    if (at >= code.Length) throw new InvalidDataException("A number runs past the charstring.");
                    Push(b <= 250 ? ((b - 247) * 256) + code[at++] + 108 : (-(b - 251) * 256) - code[at++] - 108);
                }
            }
            else if (b == 12)
            {
                if (at >= code.Length) throw new InvalidDataException("An operator runs past the charstring.");
                Escaped(code[at++]);
            }
            else if (b == 10 || b == 29)
            {
                var subrs = b == 10 ? _localSubrs : _program.GlobalSubrs;
                var index = (int)Pop() + Bias(subrs.Count);
                if (index < 0 || index >= subrs.Count) throw new InvalidDataException("A call names no subroutine.");
                Execute(subrs.Item(_program.Data, index), depth + 1);
            }
            else if (b == 11)
            {
                return;
            }
            else if (b is 19 or 20)
            {
                Stems();
                at += (_stems + 7) / 8;
            }
            else Operator(b);
        }
    }

    private void Operator(int op)
    {
        var s = _stack;
        switch (op)
        {
            case 1 or 3 or 18 or 23:
                Stems();
                return;

            case 21:
                Width(_count > 2);
                Move(s[0], s[1]);
                break;
            case 22:
                Width(_count > 1);
                Move(s[0], 0);
                break;
            case 4:
                Width(_count > 1);
                Move(0, s[0]);
                break;

            case 5:
                for (var k = 0; k + 2 <= _count; k += 2) Line(s[k], s[k + 1]);
                break;
            case 6 or 7:
            {
                var horizontal = op == 6;
                for (var k = 0; k < _count; k++, horizontal = !horizontal)
                    Line(horizontal ? s[k] : 0, horizontal ? 0 : s[k]);
                break;
            }

            case 8:
                for (var k = 0; k + 6 <= _count; k += 6) Curve(s[k], s[k + 1], s[k + 2], s[k + 3], s[k + 4], s[k + 5]);
                break;
            case 24:
            {
                var k = 0;
                for (; k + 6 <= _count - 2; k += 6) Curve(s[k], s[k + 1], s[k + 2], s[k + 3], s[k + 4], s[k + 5]);
                if (k + 2 <= _count) Line(s[k], s[k + 1]);
                break;
            }
            case 25:
            {
                var k = 0;
                for (; k + 2 <= _count - 6; k += 2) Line(s[k], s[k + 1]);
                if (k + 6 <= _count) Curve(s[k], s[k + 1], s[k + 2], s[k + 3], s[k + 4], s[k + 5]);
                break;
            }
            case 26:
            {
                var k = 0;
                double dx1 = 0;
                if (_count % 4 == 1) (dx1, k) = (s[0], 1);
                for (; k + 4 <= _count; k += 4, dx1 = 0) Curve(dx1, s[k], s[k + 1], s[k + 2], 0, s[k + 3]);
                break;
            }
            case 27:
            {
                var k = 0;
                double dy1 = 0;
                if (_count % 4 == 1) (dy1, k) = (s[0], 1);
                for (; k + 4 <= _count; k += 4, dy1 = 0) Curve(s[k], dy1, s[k + 1], s[k + 2], s[k + 3], 0);
                break;
            }
            case 30 or 31:
            {
                var horizontal = op == 31;
                for (var k = 0; k + 4 <= _count; k += 4, horizontal = !horizontal)
                {
                    var last = _count - (k + 4) == 1 ? s[k + 4] : 0;
                    if (horizontal) Curve(s[k], 0, s[k + 1], s[k + 2], last, s[k + 3]);
                    else Curve(0, s[k], s[k + 1], s[k + 2], s[k + 3], last);
                }
                break;
            }

            case 14:
                Width(_count is 1 or 5);
                if (_count == 4) Compose(s[0], s[1], (int)s[2], (int)s[3]);
                _sink.Close();
                _ended = true;
                break;

            default:
                throw new InvalidDataException($"Operator {op} is reserved.");
        }
        _count = 0;
    }

    private void Escaped(int op)
    {
        var s = _stack;
        switch (op)
        {
            case 0:   // dotsection, deprecated: nothing to draw
                _count = 0;
                return;

            case 35:
                Need(13);
                Curve(s[0], s[1], s[2], s[3], s[4], s[5]);
                Curve(s[6], s[7], s[8], s[9], s[10], s[11]);
                _count = 0;
                return;
            case 34:
                Need(7);
                Curve(s[0], 0, s[1], s[2], s[3], 0);
                Curve(s[4], 0, s[5], -s[2], s[6], 0);
                _count = 0;
                return;
            case 36:
                Need(9);
                Curve(s[0], s[1], s[2], s[3], s[4], 0);
                Curve(s[5], 0, s[6], s[7], s[8], -(s[1] + s[3] + s[7]));
                _count = 0;
                return;
            case 37:
            {
                Need(11);
                var dx = s[0] + s[2] + s[4] + s[6] + s[8];
                var dy = s[1] + s[3] + s[5] + s[7] + s[9];
                var (dx6, dy6) = Math.Abs(dx) > Math.Abs(dy) ? (s[10], -dy) : (-dx, s[10]);
                Curve(s[0], s[1], s[2], s[3], s[4], s[5]);
                Curve(s[6], s[7], s[8], s[9], dx6, dy6);
                _count = 0;
                return;
            }

            case 3: Binary((a, b) => a != 0 && b != 0 ? 1 : 0); return;
            case 4: Binary((a, b) => a != 0 || b != 0 ? 1 : 0); return;
            case 5: Push(Pop() == 0 ? 1 : 0); return;
            case 9: Push(Math.Abs(Pop())); return;
            case 10: Binary((a, b) => a + b); return;
            case 11: Binary((a, b) => a - b); return;
            case 12: Binary((a, b) => b == 0 ? 0 : a / b); return;
            case 14: Push(-Pop()); return;
            case 15: Binary((a, b) => a == b ? 1 : 0); return;
            case 18: Pop(); return;
            case 20:
            {
                var index = (int)Pop();
                var value = Pop();
                if (index is >= 0 and < TransientSize) _transient[index] = value;
                return;
            }
            case 21:
            {
                var index = (int)Pop();
                Push(index is >= 0 and < TransientSize ? _transient[index] : 0);
                return;
            }
            case 22:
            {
                var v2 = Pop();
                var v1 = Pop();
                var s2 = Pop();
                var s1 = Pop();
                Push(v1 <= v2 ? s1 : s2);
                return;
            }
            case 23: Push(1 - _random.NextDouble()); return;
            case 24: Binary((a, b) => a * b); return;
            case 26: Push(Math.Sqrt(Math.Max(0, Pop()))); return;
            case 27:
            {
                var top = Pop();
                Push(top);
                Push(top);
                return;
            }
            case 28:
            {
                var b = Pop();
                var a = Pop();
                Push(b);
                Push(a);
                return;
            }
            case 29:
            {
                var index = (int)Pop();
                if (_count == 0) throw new InvalidDataException("index reads an empty stack.");
                Push(_stack[_count - 1 - Math.Clamp(index < 0 ? 0 : index, 0, _count - 1)]);
                return;
            }
            case 30:
            {
                var shift = (int)Pop();
                var n = (int)Pop();
                if (n <= 0 || n > _count) throw new InvalidDataException("roll turns more than the stack holds.");
                var first = _count - n;
                var turned = new double[n];
                for (var k = 0; k < n; k++) turned[(((k + shift) % n) + n) % n] = _stack[first + k];
                turned.CopyTo(_stack, first);
                return;
            }

            default:
                throw new InvalidDataException($"Operator 12 {op} is reserved.");
        }
    }

    /// <summary>Stems and hint masks: counted, as a mask's length depends on them, and otherwise passed over.</summary>
    private void Stems()
    {
        Width(_count % 2 == 1);
        _stems += _count / 2;
        _count = 0;
    }

    /// <summary>The first stack-clearing operator may carry the glyph's width beneath its own operands; it is dropped.</summary>
    private void Width(bool carried)
    {
        if (_widthRead) return;
        _widthRead = true;
        if (!carried || _count == 0) return;

        Array.Copy(_stack, 1, _stack, 0, _count - 1);
        _count--;
    }

    /// <summary>A four-argument <c>endchar</c>: the base glyph, then the accent placed by its offset — both by their standard codes.</summary>
    private void Compose(double adx, double ady, int baseCode, int accentCode)
    {
        if (_program.GlyphOfStandardCode(baseCode) is not { } baseGlyph || _program.GlyphOfStandardCode(accentCode) is not { } accent)
            throw new InvalidDataException("endchar composes glyphs the program does not have.");

        _sink.Close();
        if (!Draw(_program, baseGlyph, _sink, _offsetX, _offsetY, _composeDepth + 1)
            || !Draw(_program, accent, _sink, _offsetX + adx, _offsetY + ady, _composeDepth + 1))
            throw new InvalidDataException("A composed glyph does not draw.");
    }

    private void Move(double dx, double dy)
    {
        _x += dx;
        _y += dy;
        _sink.MoveTo(_x + _offsetX, _y + _offsetY);
    }

    private void Line(double dx, double dy)
    {
        _x += dx;
        _y += dy;
        _sink.LineTo(_x + _offsetX, _y + _offsetY);
    }

    private void Curve(double dxa, double dya, double dxb, double dyb, double dxc, double dyc)
    {
        var (x1, y1) = (_x + dxa, _y + dya);
        var (x2, y2) = (x1 + dxb, y1 + dyb);
        (_x, _y) = (x2 + dxc, y2 + dyc);
        _sink.CubicTo(x1 + _offsetX, y1 + _offsetY, x2 + _offsetX, y2 + _offsetY, _x + _offsetX, _y + _offsetY);
    }

    private void Need(int operands)
    {
        if (_count < operands) throw new InvalidDataException("An operator has fewer operands than it takes.");
    }

    private void Binary(Func<double, double, double> operation)
    {
        var b = Pop();
        var a = Pop();
        Push(operation(a, b));
    }

    private void Push(double value)
    {
        if (_count >= MaxStack) throw new InvalidDataException("The charstring overflows its stack.");
        _stack[_count++] = value;
    }

    private double Pop()
    {
        if (_count == 0) throw new InvalidDataException("The charstring reads an empty stack.");
        return _stack[--_count];
    }

    /// <summary>What a subroutine's number is counted from, by how many there are.</summary>
    private static int Bias(int count) => count < 1240 ? 107 : count < 33900 ? 1131 : 32768;
}
