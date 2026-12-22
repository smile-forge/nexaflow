using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Nexaflow.Markdown.Editing;

/// <summary>
/// What a version's characters come to, short enough to keep: the same for the same characters, whichever way they are held, and different
/// for any others. Whatever is kept by what was written is kept by this rather than by the version, so knowing it again reads nothing — a
/// version over a file cannot be read once the file is closed — and keeping it holds no document.
/// </summary>
internal sealed record ContentFingerprint(UInt128 Leading, UInt128 Trailing)
{
    /// <summary>The fingerprint of the characters <paramref name="chunks"/> hold between them, wherever they are cut.</summary>
    public static ContentFingerprint Of(IEnumerable<ReadOnlyMemory<char>> chunks)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var chunk in chunks) hash.AppendData(MemoryMarshal.AsBytes(chunk.Span));

        Span<UInt128> halves = stackalloc UInt128[2];
        hash.GetHashAndReset(MemoryMarshal.AsBytes(halves));

        return new(halves[0], halves[1]);
    }
}
