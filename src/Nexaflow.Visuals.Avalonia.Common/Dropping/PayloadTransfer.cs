using System.Text;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Nexaflow.Interaction;

namespace Nexaflow.Visuals.Avalonia.Common.Dropping;

/// <summary>
/// An <see cref="IDragPayload"/> as a data transfer, for the clipboard or a drag out: the one place <see cref="DragKinds"/>
/// are written in the formats other applications read, as <see cref="DataTransferPayload"/> is the one place they are read
/// back. A kind of the app's own goes under its own name, for the app's own paste and drop to find — words as Windows
/// carries them, so WPF reads them too, and anything else only within the process; other applications pass over a format
/// they do not know.
/// </summary>
public static class PayloadTransfer
{
    /// <summary>
    /// <paramref name="payload"/> in every format another application could want it in: words as Unicode text; HTML and rich text
    /// in the clipboard's own formats; a picture as a bitmap, which Windows is offered as PNG too, its transparency kept; files as a
    /// drop list, with whether a paste moves or copies them. A file is found through <paramref name="storage"/>, and one that
    /// is not on disk is not offered.
    /// </summary>
    public static async Task<DataTransfer> FromAsync(IDragPayload payload, IStorageProvider storage)
    {
        var data = new DataTransfer();
        var words = new DataTransferItem();

        if (payload.Text() is { } text) words.SetText(text);
        if (payload.Html() is { } html) words.Set(DropFormats.Html, Terminated(html, Encoding.UTF8));
        if (payload.Rtf() is { } rtf) words.Set(DropFormats.Rtf, Terminated(rtf, Encoding.Latin1));
        if (payload.Image() is { } png) words.SetBitmap(new Bitmap(new MemoryStream(png)));

        var files = new List<IStorageItem>();
        foreach (var path in payload.Files())
            if (await ItemAtAsync(storage, path) is { } item) files.Add(item);
        if (files.Count > 0)
        {
            var effect = payload.Contains(DragKinds.FilesCut) ? DragDropEffects.Move : DragDropEffects.Copy;
            words.Set(DropFormats.PreferredDropEffect, BitConverter.GetBytes((int)effect));
        }

        if (payload is ComposedPayload composed)
            foreach (var kind in composed.Kinds)
            {
                if (DragKinds.Shared.Contains(kind) || kind == DragKinds.FilesCut) continue;
                switch (composed.Read(kind))
                {
                    case string own:       words.Set(DropFormats.Words(kind), Terminated(own, Encoding.Unicode)); break;
                    case { } inProcess:    words.Set(DropFormats.InProcess(kind), inProcess); break;
                }
            }

        if (words.Formats.Count > 0) data.Add(words);
        foreach (var file in files) data.Add(DataTransferItem.CreateFile(file));
        return data;
    }

    /// <summary>The folder or file at <paramref name="path"/>, as the platform's storage knows it; null where there is neither.</summary>
    private static async Task<IStorageItem?> ItemAtAsync(IStorageProvider storage, string path)
        => await storage.TryGetFolderFromPathAsync(path) as IStorageItem ?? await storage.TryGetFileFromPathAsync(path);

    private static byte[] Terminated(string words, Encoding encoding) => encoding.GetBytes(words + '\0');
}
