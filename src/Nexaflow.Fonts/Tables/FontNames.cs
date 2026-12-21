using System.Globalization;
using System.Text;

namespace Nexaflow.Fonts;

/// <summary>
/// A face's <c>name</c> table: its family, face, copyright, licence and the rest, each possibly in several languages. A name is
/// read in the user's language where the font carries it, then in US English, then in whatever it has.
/// </summary>
public sealed class FontNames
{
    public const int Copyright = 0;
    public const int Family = 1;
    public const int Subfamily = 2;
    public const int FullName = 4;
    public const int Version = 5;

    public const int PostScriptName = 6;
    public const int Trademark = 7;
    public const int Manufacturer = 8;
    public const int Designer = 9;
    public const int Description = 10;
    public const int VendorUrl = 11;
    public const int DesignerUrl = 12;
    public const int License = 13;
    public const int TypographicFamily = 16;
    public const int TypographicSubfamily = 17;
    public const int SampleText = 19;
    public const int WwsSubfamily = 22;

    private const int WindowsPlatform = 3;
    private const int UnicodePlatform = 0;
    private const int MacPlatform = 1;
    private const int UsEnglish = 0x0409;

    private readonly Dictionary<int, List<Record>> _byId;

    private FontNames(Dictionary<int, List<Record>> byId) => _byId = byId;

    private readonly record struct Record(int Platform, int Language, string Text);

    public static FontNames Read(ReadOnlySpan<byte> table)
    {
        var byId = new Dictionary<int, List<Record>>();
        if (table.Length < 6) return new(byId);

        int count = SfntBytes.U16(table, 2);
        int strings = SfntBytes.U16(table, 4);
        for (var i = 0; i < count; i++)
        {
            var at = 6 + i * 12;
            if (at + 12 > table.Length) break;

            int platform = SfntBytes.U16(table, at);
            int encoding = SfntBytes.U16(table, at + 2);
            int language = SfntBytes.U16(table, at + 4);
            int id = SfntBytes.U16(table, at + 6);
            int length = SfntBytes.U16(table, at + 8);
            int offset = strings + SfntBytes.U16(table, at + 10);
            if (offset + length > table.Length) continue;

            var text = Decode(table.Slice(offset, length), platform, encoding);
            if (string.IsNullOrWhiteSpace(text)) continue;

            if (!byId.TryGetValue(id, out var records)) byId[id] = records = [];
            records.Add(new Record(platform, language, text.Trim()));
        }
        return new(byId);
    }

    /// <summary>Name <paramref name="id"/> in the user's language, US English, or any — null when the font does not give it.</summary>
    public string? Get(int id)
    {
        if (!_byId.TryGetValue(id, out var records)) return null;

        var mine = CultureInfo.CurrentUICulture.LCID;
        return Find(records, r => r.Platform == WindowsPlatform && r.Language == mine)
            ?? Find(records, r => r.Platform == WindowsPlatform && r.Language == UsEnglish)
            ?? Find(records, r => r.Platform == WindowsPlatform)
            ?? Find(records, r => r.Platform == UnicodePlatform)
            ?? records[0].Text;
    }

    /// <summary>Every text the table holds for <paramref name="id"/>, in any platform or language, each once — a family's localized names among them.</summary>
    public IReadOnlyList<string> Every(int id) =>
        _byId.TryGetValue(id, out var records) ? records.Select(r => r.Text).Distinct(StringComparer.Ordinal).ToList() : [];

    private static string? Find(List<Record> records, Func<Record, bool> match)
    {
        foreach (var record in records)
            if (match(record)) return record.Text;
        return null;
    }

    private static string? Decode(ReadOnlySpan<byte> bytes, int platform, int encoding) => platform switch
    {
        WindowsPlatform or UnicodePlatform => Encoding.BigEndianUnicode.GetString(bytes),
        MacPlatform when encoding == 0 => Encoding.Latin1.GetString(bytes),   // Mac Roman: its ASCII half is all a name needs
        _ => null,
    };
}
