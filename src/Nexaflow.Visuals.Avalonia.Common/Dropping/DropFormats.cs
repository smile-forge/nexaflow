using Avalonia.Input;
using Nexaflow.Interaction;

namespace Nexaflow.Visuals.Avalonia.Common.Dropping;

/// <summary>
/// The formats other applications drag and copy in, by the names Windows gives them: what <see cref="DataTransferPayload"/>
/// reads and <see cref="PayloadTransfer"/> writes, beyond the words, files and bitmaps Avalonia names itself.
/// </summary>
internal static class DropFormats
{
    /// <summary>The clipboard's HTML: UTF-8, ended by a NUL.</summary>
    public static readonly DataFormat<byte[]> Html = DataFormat.CreateBytesPlatformFormat("HTML Format");

    /// <summary>The clipboard's rich text: RTF, which is ASCII whatever it spells, ended by a NUL.</summary>
    public static readonly DataFormat<byte[]> Rtf = DataFormat.CreateBytesPlatformFormat("Rich Text Format");

    /// <summary>A picture as the source encoded it, transparency and all, where it offers one.</summary>
    public static readonly DataFormat<byte[]> Png = DataFormat.CreateBytesPlatformFormat("PNG");

    /// <summary>How Windows says whether files were cut or copied: a little-endian DROPEFFECT.</summary>
    public static readonly DataFormat<byte[]> PreferredDropEffect = DataFormat.CreateBytesPlatformFormat("Preferred DropEffect");

    /// <summary>A link, as Windows, older Windows and Firefox each offer one.</summary>
    public static readonly DataFormat<byte[]>[] Links =
    [
        DataFormat.CreateBytesPlatformFormat("UniformResourceLocatorW"),
        DataFormat.CreateBytesPlatformFormat("UniformResourceLocator"),
        DataFormat.CreateBytesPlatformFormat("text/x-moz-url"),
    ];

    /// <summary>A kind of the app's own that is words, under its own name: UTF-16, ended by a NUL, as WPF writes one.</summary>
    public static DataFormat<byte[]> Words(string kind) => DataFormat.CreateBytesPlatformFormat(kind);

    /// <summary>A kind of the app's own that is an object — a dragged tab, a row — which never leaves the process.</summary>
    public static DataFormat<object> InProcess(string kind) => DataFormat.CreateInProcessFormat<object>(kind);

    /// <summary>Every format <paramref name="kinds"/> are read from — what reading them asynchronously has to fetch first.</summary>
    public static IReadOnlySet<DataFormat> For(IEnumerable<string> kinds)
    {
        var formats = new HashSet<DataFormat>();
        foreach (var kind in kinds)
        {
            switch (kind)
            {
                case DragKinds.Files or DragKinds.FilesCut or DragKinds.FileContents or DragKinds.StagedFiles:
                    // A link's .url file is told from a file by the link it comes with.
                    formats.UnionWith([DataFormat.File, PreferredDropEffect, DataFormat.Text, .. Links]);
                    break;
                case DragKinds.Link:
                    formats.UnionWith([DataFormat.Text, .. Links]);
                    break;
                case DragKinds.Text:
                    formats.Add(DataFormat.Text);
                    break;
                case DragKinds.Html:
                    formats.Add(Html);
                    break;
                case DragKinds.Rtf:
                    formats.Add(Rtf);
                    break;
                case DragKinds.Image:
                    formats.UnionWith([Png, DataFormat.Bitmap]);
                    break;
                default:
                    formats.UnionWith([Words(kind), InProcess(kind)]);
                    break;
            }
        }
        return formats;
    }
}
