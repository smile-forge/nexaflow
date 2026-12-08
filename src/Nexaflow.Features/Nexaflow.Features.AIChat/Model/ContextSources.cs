using System.IO;
using System.Text;
using Nexaflow.Features.Common;
using Nexaflow.IO.Common;
using Nexaflow.Localization.Formatting;

namespace Nexaflow.Features.AIChat.Model;

/// <summary>
/// What each thing pinned to a conversation puts in front of the model: a page's own context — a folder tab's with its listing beside
/// it, so the model sees what is in the folder and not only its path — and an attached file's text. Read synchronously, as the prompt is
/// built, so only what is on this disk is read; anything elsewhere is given by its path.
/// </summary>
public static class ContextSources
{
    /// <summary>How much of an attached file is read: past this the text is cut, and says so.</summary>
    public const int FileTextCap = 32 * 1024;

    /// <summary>The context <paramref name="page"/> gives, or nothing while it has no view-model to give it.</summary>
    public static string PageText(Page page)
    {
        if (page.ViewModel is not IPageViewModel vm) return string.Empty;

        var own = vm.GetContext();

        // A folder tab names itself by its structured context; the listing is what makes it worth pinning.
        if (vm.GetContextObject() is FileSystemContext { CurrentPath.Length: > 0 } folder)
        {
            var listing = FolderListing(folder.CurrentPath);
            if (listing.Length > 0)
                return string.IsNullOrEmpty(own) ? listing : $"{own}\n{listing}";
        }
        return own;
    }

    [LocalDiskOnly("a pinned folder listed for the context when it is on this disk; the context is built synchronously, so one anywhere else is given by its path")]
    private static string FolderListing(string folderPath)
    {
        try
        {
            if (!Directory.Exists(folderPath)) return string.Empty;
            var folder = new DirectoryInfo(folderPath);
            var text = new StringBuilder();
            text.Append("Path: ").AppendLine(folderPath);
            text.AppendLine("Contents:");

            foreach (var d in folder.EnumerateDirectories().Take(200))
                text.Append("  [DIR]  ").Append(d.Name).Append('/').Append("  ")
                    .AppendLine(d.LastWriteTime.ToString("yyyy-MM-dd HH:mm"));

            foreach (var f in folder.EnumerateFiles().Take(400))
            {
                var kind = string.IsNullOrEmpty(f.Extension) ? "FILE" : f.Extension.TrimStart('.').ToUpperInvariant();
                text.Append("  [").Append(kind).Append("]  ").Append(f.Name).Append("  ")
                    .Append(SizeFormatter.FormatBytes(f.Length)).Append("  ")
                    .AppendLine(f.LastWriteTime.ToString("yyyy-MM-dd HH:mm"));
            }
            return text.ToString();
        }
        catch { return string.Empty; }
    }

    /// <summary>
    /// The text of the file at <paramref name="path"/>, cut at <see cref="FileTextCap"/>, or null when it is missing, unreadable or looks
    /// binary — so the model sees what an attachment says rather than only that it was attached.
    /// </summary>
    [LocalDiskOnly("a pinned file read for the context when it is on this disk; the context is built synchronously, so one anywhere else is given by its path")]
    public static string? FileText(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var length = new FileInfo(path).Length;
            var take   = (int)Math.Min(length, FileTextCap);
            var bytes  = new byte[take];
            using (var stream = File.OpenRead(path))
                stream.ReadExactly(bytes, 0, take);
            if (Array.IndexOf(bytes, (byte)0) >= 0) return null;   // looks binary

            var text = Encoding.UTF8.GetString(bytes);
            return length > FileTextCap ? text + $"\n…(truncated — first {FileTextCap / 1024} KB)" : text;
        }
        catch { return null; }
    }
}
