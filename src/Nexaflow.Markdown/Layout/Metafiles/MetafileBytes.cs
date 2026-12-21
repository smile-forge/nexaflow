using System.Buffers.Binary;
using System.Text;
using Nexaflow.Markdown.Rtf;

namespace Nexaflow.Markdown.Layout.Metafiles;

/// <summary>
/// A metafile's bytes read as it writes them — little-endian, a field at a time — where a read past the end reads nought rather than
/// throwing, so a record cut short draws what it holds and the rest of the picture plays on.
/// </summary>
internal readonly struct MetafileBytes(byte[] bytes)
{
    public byte[] Bytes { get; } = bytes;

    public int Length => Bytes.Length;

    /// <summary>Whether <paramref name="count"/> bytes stand from <paramref name="at"/>.</summary>
    public bool Has(int at, int count) => at >= 0 && count >= 0 && at <= Bytes.Length - count;

    public byte U8(int at) => Has(at, 1) ? Bytes[at] : (byte)0;

    public short I16(int at) => Has(at, 2) ? BinaryPrimitives.ReadInt16LittleEndian(Bytes.AsSpan(at)) : (short)0;

    public ushort U16(int at) => Has(at, 2) ? BinaryPrimitives.ReadUInt16LittleEndian(Bytes.AsSpan(at)) : (ushort)0;

    public int I32(int at) => Has(at, 4) ? BinaryPrimitives.ReadInt32LittleEndian(Bytes.AsSpan(at)) : 0;

    public uint U32(int at) => Has(at, 4) ? BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(at)) : 0;

    public float F32(int at) => Has(at, 4) ? BinaryPrimitives.ReadSingleLittleEndian(Bytes.AsSpan(at)) : 0;

    /// <summary><paramref name="count"/> UTF-16 characters from <paramref name="at"/>, as many as stand there.</summary>
    public string Utf16(int at, int count)
    {
        count = Math.Max(0, Math.Min(count, (Bytes.Length - Math.Max(0, at)) / 2));
        return at < 0 || count == 0 ? string.Empty : Encoding.Unicode.GetString(Bytes, at, count * 2);
    }

    /// <summary><paramref name="count"/> single-byte characters from <paramref name="at"/>, read as Latin-1 — the code page a metafile's words are mostly written in.</summary>
    public string Bytewise(int at, int count)
    {
        count = Math.Max(0, Math.Min(count, Bytes.Length - Math.Max(0, at)));
        return at < 0 || count == 0 ? string.Empty : Encoding.Latin1.GetString(Bytes, at, count);
    }

    /// <summary><paramref name="count"/> single-byte characters from <paramref name="at"/>, read in the character set <paramref name="charset"/> names.</summary>
    public string Said(int at, int count, int charset)
    {
        count = Math.Max(0, Math.Min(count, Bytes.Length - Math.Max(0, at)));
        if (at < 0 || count == 0) return string.Empty;

        var symbol = charset == RtfCodePages.SymbolCharset;
        return RtfCodePages.Decode(Bytes.AsSpan(at, count), RtfCodePages.OfCharset(charset) ?? RtfCodePages.Western, symbol);
    }

    /// <summary>A name written in a fixed field of <paramref name="characters"/> characters, up to the first nought.</summary>
    public string Named(int at, int characters, bool wide)
    {
        var said = wide ? Utf16(at, characters) : Bytewise(at, characters);
        var end = said.IndexOf('\0');
        return (end < 0 ? said : said[..end]).Trim();
    }

    /// <summary>The bytes from <paramref name="at"/> on, <paramref name="count"/> of them, or none where they do not all stand.</summary>
    public byte[] Slice(int at, int count) => Has(at, count) && count > 0 ? Bytes.AsSpan(at, count).ToArray() : [];
}
