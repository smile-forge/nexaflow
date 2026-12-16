namespace Nexaflow.Tests.Fixtures;

/// <summary>Windows metafiles small enough to write out word by word, for what plays them.</summary>
public static class PlaceableMetafile
{
    /// <summary>
    /// A placeable header saying an inch by half an inch at 1440 to the inch, then a metafile of nothing but its own header and end: played at
    /// the reader's 96 to the inch, 96 by 48 pixels.
    /// </summary>
    public static byte[] InchByHalfAnInch()
    {
        var bytes = new List<byte>();
        void Words(params ushort[] words) { foreach (var word in words) bytes.AddRange(BitConverter.GetBytes(word)); }

        Words(0xCDD7, 0x9AC6, 0, 0, 0, 1440, 720, 1440, 0, 0);
        var sum = (ushort)0;
        for (var at = 0; at < 20; at += 2) sum ^= BitConverter.ToUInt16([.. bytes], at);
        Words(sum);
        Words(1, 9, 0x0300, 12, 0, 0, 3, 0, 0);
        Words(3, 0, 0);
        return [.. bytes];
    }
}
