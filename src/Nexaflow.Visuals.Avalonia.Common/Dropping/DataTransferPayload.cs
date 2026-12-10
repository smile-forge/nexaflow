using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Nexaflow.Interaction;

namespace Nexaflow.Visuals.Avalonia.Common.Dropping;

/// <summary>
/// A data transfer — a drag's, or what the clipboard held — as an <see cref="IDragPayload"/>: the one place the formats
/// other applications use are turned into <see cref="DragKinds"/>, as <see cref="PayloadTransfer"/> is the one place they
/// are written. Each is worked out once and kept, since a hover asks on every move of the pointer.
/// <para>
/// A file with no path of its own — an attachment dragged out of a mail, an entry in a zip — is opened for it by the
/// platform, which holds the source's operation open until it is let go: disposing the payload lets go of every such file
/// it read.
/// </para>
/// </summary>
public sealed class DataTransferPayload : IDragPayload, IDisposable
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private readonly Dictionary<string, bool> _contains = new(StringComparer.Ordinal);
    private IDataTransfer? _data;
    private IStorageItem[]? _items;
    private string[]? _files;
    private IReadOnlyList<CarriedFile>? _contents;
    private string? _link, _text;
    private bool _readLink, _readText;

    public DataTransferPayload(IDataTransfer data) => _data = data;

    /// <summary>
    /// What <paramref name="data"/> — the clipboard's, read asynchronously — holds of <paramref name="kinds"/>, fetched first
    /// so that it reads as a drag's does. Dispose it once what it carries is taken.
    /// </summary>
    public static async Task<DataTransferPayload> ReadAsync(IAsyncDataTransfer data, IReadOnlyCollection<string> kinds)
        => new(await TakenTransfer.ReadAsync(data, DropFormats.For(kinds)));

    internal bool Wraps(IDataTransfer data) => ReferenceEquals(_data, data);

    /// <summary>The transfer is over: neither it nor a file it carried with no path of its own is held or read again.</summary>
    public void Dispose()
    {
        _data = null;
        foreach (var item in _items ?? [])
            if (item.TryGetLocalPath() is null) item.Dispose();
    }

    public bool Contains(string kind)
    {
        if (_data is null) return false;
        if (_contains.TryGetValue(kind, out var known)) return known;

        return _contains[kind] = kind switch
        {
            DragKinds.Files        => Files().Length > 0,
            DragKinds.FilesCut     => Files().Length > 0 && Cut(),
            DragKinds.FileContents => Contents().Count > 0,
            DragKinds.Link         => Link() is not null,
            DragKinds.Text         => Present(DataFormat.Text),
            DragKinds.Html         => Present(DropFormats.Html),
            DragKinds.Rtf          => Present(DropFormats.Rtf),
            DragKinds.Image        => Present(DropFormats.Png) || Present(DataFormat.Bitmap),
            _                      => Present(DropFormats.Words(kind)) || Present(DropFormats.InProcess(kind)),
        };
    }

    public object? Read(string kind)
    {
        if (!Contains(kind)) return null;

        return kind switch
        {
            DragKinds.Files        => Files(),
            DragKinds.FilesCut     => true,
            DragKinds.FileContents => Contents(),
            DragKinds.Link         => Link(),
            DragKinds.Text         => Text(),
            DragKinds.Html         => Terminated(Raw(DropFormats.Html), Encoding.UTF8),
            DragKinds.Rtf          => Terminated(Raw(DropFormats.Rtf), Encoding.Latin1),
            DragKinds.Image        => Picture(),
            _                      => Terminated(Raw(DropFormats.Words(kind)), Encoding.Unicode) ?? Raw(DropFormats.InProcess(kind)),
        };
    }

    private IStorageItem[] Items()
    {
        if (_items is not null) return _items;
        if (_data is not { } data) return [];

        var items = new List<IStorageItem>();
        foreach (var item in data.Items)
            if (item.Formats.Contains(DataFormat.File) && Raw(item, DataFormat.File) is IStorageItem carried)
                items.Add(carried);
        return _items = [.. items];
    }

    private string[] Files() => _files ??= [.. Items().Select(item => item.TryGetLocalPath()).OfType<string>()];

    /// <summary>Whether the source said its files are to be moved where they land: Explorer's cut, and ours.</summary>
    private bool Cut()
        => Raw(DropFormats.PreferredDropEffect) is byte[] { Length: >= 4 } effect
           && ((DragDropEffects)BitConverter.ToInt32(effect, 0)).HasFlag(DragDropEffects.Move);

    private IReadOnlyList<CarriedFile> Contents()
    {
        if (_contents is not null) return _contents;
        if (Files().Length > 0) return _contents = [];

        var files = Items().Where(item => item.TryGetLocalPath() is null).OfType<IStorageFile>()
                           .Select(file => new CarriedFile(file.Name, false, into => CopyOut(file, into)))
                           .ToList();

        // A link dragged out of a browser also offers itself as a .url file of its own making: that is the link.
        var onlyTheLink = files.Count == 1 && Path.GetExtension(files[0].Name).Equals(".url", StringComparison.OrdinalIgnoreCase)
                          && Link() is not null;
        return _contents = onlyTheLink ? [] : files;
    }

    /// <summary>
    /// A carried file's content, read while the drop is still being answered. The platform opens its stream at once — its
    /// task is already complete — so the wait costs nothing; a file is read once.
    /// </summary>
    private static void CopyOut(IStorageFile file, Stream into)
    {
        using var content = file.OpenReadAsync().GetAwaiter().GetResult();
        content.CopyTo(into);
    }

    private string? Link()
    {
        if (_readLink) return _link;
        _readLink = true;

        foreach (var format in DropFormats.Links)
            if (WebLinks.Decode(Raw(format)) is { } address)
                return _link = address;

        return _link = WebLinks.SingleAddress(Text());
    }

    private string? Text()
    {
        if (_readText) return _text;
        _readText = true;
        return _text = Raw(DataFormat.Text) as string;
    }

    private byte[]? Picture()
    {
        // As the source encoded it where it did: a bitmap read back loses what the encoding chose.
        if (Raw(DropFormats.Png) is byte[] encoded && encoded.AsSpan().StartsWith(PngSignature)) return encoded;
        if (Raw(DataFormat.Bitmap) is not Bitmap bitmap) return null;

        using var png = new MemoryStream();
        bitmap.Save(png, new PngBitmapEncoderOptions());
        return png.ToArray();
    }

    /// <summary>Words a source wrote as bytes, to the NUL that ends them; words it gave as words, as they are.</summary>
    private static string? Terminated(object? raw, Encoding encoding) => raw switch
    {
        string words => words,
        byte[] bytes => encoding.GetString(bytes).Split('\0', 2)[0],
        _            => null,
    };

    private bool Present(DataFormat format) => _data?.Formats.Contains(format) == true;

    private object? Raw(DataFormat format)
    {
        if (_data is not { } data) return null;
        foreach (var item in data.Items)
            if (item.Formats.Contains(format))
                return Raw(item, format);
        return null;
    }

    private static object? Raw(IDataTransferItem item, DataFormat format)
    {
        // A source offering a format and failing to render it is a source without it.
        try { return item.TryGetRaw(format); }
        catch (Exception failure) when (IsUnrendered(failure)) { return null; }
    }

    internal static bool IsUnrendered(Exception failure)
        => failure is COMException or OutOfMemoryException or NotSupportedException or IOException;
}
