using System.Buffers.Binary;

namespace Nexaflow.Media.Audio;

/// <summary>One page of an Ogg stream: where it starts in the file, the granule position its last finished packet ends at (-1 when
/// no packet finishes on it), and whether it opens with the rest of a packet begun on the page before.</summary>
internal readonly record struct OggPage(long Offset, long Granule, bool Continued);

/// <summary>
/// The packets of an Ogg file's first logical stream, read in order from any page (RFC 3533). Every page of the stream is
/// indexed when the file is opened — its header only, the bodies skipped — so a reader can go straight to the page a granule
/// position falls on. Each page read is checked against its CRC. A packet is assembled in a buffer kept from one to the next, so
/// reading allocates nothing once the largest packet has been seen.
/// </summary>
internal sealed class OggPackets
{
    private const int HeaderSize = 27;
    private static readonly uint[] CrcTable = MakeCrcTable();

    private readonly Stream _file;
    private readonly List<OggPage> _pages = [];
    private readonly byte[] _header = new byte[HeaderSize + byte.MaxValue];
    private readonly byte[] _body = new byte[byte.MaxValue * byte.MaxValue];
    private readonly int _serial;
    private byte[] _packet = new byte[8192];
    private int _packetLength, _segmentCount, _segmentAt, _bodyAt, _next;

    /// <summary>The page laces of a packet begun before the reader started are dropped until that packet ends.</summary>
    private bool _droppingContinuation;

    /// <exception cref="InvalidDataException">The file does not open with an Ogg page.</exception>
    public OggPackets(Stream file)
    {
        _file = file;
        long offset = 0;
        int serial = 0;
        while (true)
        {
            _file.Position = offset;
            if (_file.ReadAtLeast(_header.AsSpan(0, HeaderSize), HeaderSize, throwOnEndOfStream: false) < HeaderSize) break;
            if (!_header.AsSpan(0, 4).SequenceEqual("OggS"u8)) break;   // what follows the last page is not the stream's
            int segments = _header[26];
            if (_file.ReadAtLeast(_header.AsSpan(HeaderSize, segments), segments, throwOnEndOfStream: false) < segments) break;
            int body = 0;
            foreach (var lace in _header.AsSpan(HeaderSize, segments)) body += lace;
            int pageSerial = BinaryPrimitives.ReadInt32LittleEndian(_header.AsSpan(14));
            if (_pages.Count == 0) serial = pageSerial;
            if (pageSerial == serial)
                _pages.Add(new OggPage(offset, BinaryPrimitives.ReadInt64LittleEndian(_header.AsSpan(6)), (_header[5] & 1) != 0));
            offset += HeaderSize + segments + body;
        }
        if (_pages.Count == 0) throw new InvalidDataException("There is no Ogg page here.");
        _serial = serial;
    }

    /// <summary>Every page of the stream, in order.</summary>
    public IReadOnlyList<OggPage> Pages => _pages;

    /// <summary>The page the next one read is.</summary>
    public int NextPage => _next;

    /// <summary>
    /// Reads on from page <paramref name="page"/>. With <paramref name="afterFinishedPackets"/> the packets that finish on that page
    /// are passed over, so the next packet read is the one that starts after them — the packet the page's granule position ends
    /// just before; otherwise the next packet is the first that begins on it.
    /// </summary>
    public void StartAt(int page, bool afterFinishedPackets)
    {
        _next = page;
        _segmentAt = _segmentCount = 0;
        _packetLength = 0;
        // A page that opens with the end of a packet begun before it: that packet is not read.
        _droppingContinuation = !afterFinishedPackets && page < _pages.Count && _pages[page].Continued;
        if (!afterFinishedPackets || !LoadPage()) return;

        int lastFinished = -1;
        for (int s = 0; s < _segmentCount; s++)
            if (_header[HeaderSize + s] < byte.MaxValue) lastFinished = s;
        for (int s = 0; s <= lastFinished; s++) _bodyAt += _header[HeaderSize + s];
        _segmentAt = lastFinished + 1;
        _droppingContinuation = false;
    }

    /// <summary>The next whole packet, valid until the next read; false once the stream has ended.</summary>
    /// <exception cref="InvalidDataException">A page is damaged: its CRC does not match.</exception>
    public bool TryRead(out ReadOnlySpan<byte> packet)
    {
        _packetLength = 0;
        while (true)
        {
            if (_segmentAt >= _segmentCount)
            {
                if (!LoadPage())
                {
                    packet = default;
                    return false;
                }
                continue;
            }

            int lace = _header[HeaderSize + _segmentAt++];
            if (!_droppingContinuation) Append(_body.AsSpan(_bodyAt, lace));
            _bodyAt += lace;
            if (lace == byte.MaxValue) continue;
            if (_droppingContinuation)
            {
                _droppingContinuation = false;
                continue;
            }
            packet = _packet.AsSpan(0, _packetLength);
            return true;
        }
    }

    /// <summary>Reads page <see cref="_next"/> whole and checks it; false past the last.</summary>
    private bool LoadPage()
    {
        if (_next >= _pages.Count) return false;
        var page = _pages[_next++];
        _file.Position = page.Offset;
        _file.ReadExactly(_header.AsSpan(0, HeaderSize));
        _segmentCount = _header[26];
        _file.ReadExactly(_header.AsSpan(HeaderSize, _segmentCount));
        int body = 0;
        foreach (var lace in _header.AsSpan(HeaderSize, _segmentCount)) body += lace;
        _file.ReadExactly(_body.AsSpan(0, body));

        uint expected = BinaryPrimitives.ReadUInt32LittleEndian(_header.AsSpan(22));
        _header.AsSpan(22, 4).Clear();
        uint crc = Crc(0, _header.AsSpan(0, HeaderSize + _segmentCount));
        if (Crc(crc, _body.AsSpan(0, body)) != expected)
            throw new InvalidDataException($"Ogg page {_next - 1} of stream {_serial:X8} is damaged: its CRC does not match.");

        _segmentAt = 0;
        _bodyAt = 0;
        return true;
    }

    private void Append(ReadOnlySpan<byte> bytes)
    {
        if (_packetLength + bytes.Length > _packet.Length) Array.Resize(ref _packet, Math.Max(_packet.Length * 2, _packetLength + bytes.Length));
        bytes.CopyTo(_packet.AsSpan(_packetLength));
        _packetLength += bytes.Length;
    }

    /// <summary>Ogg's CRC-32: polynomial 0x04C11DB7, most significant bit first, from zero and not inverted.</summary>
    private static uint Crc(uint crc, ReadOnlySpan<byte> bytes)
    {
        foreach (var b in bytes) crc = (crc << 8) ^ CrcTable[(byte)(crc >> 24) ^ b];
        return crc;
    }

    private static uint[] MakeCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint r = i << 24;
            for (int bit = 0; bit < 8; bit++) r = (r & 0x80000000) != 0 ? (r << 1) ^ 0x04C11DB7 : r << 1;
            table[i] = r;
        }
        return table;
    }
}
